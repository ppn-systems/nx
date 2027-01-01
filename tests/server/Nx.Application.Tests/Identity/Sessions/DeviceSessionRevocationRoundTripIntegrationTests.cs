// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>
/// Proves on PostgreSQL that revoking the other sessions of a member deletes every token-lookup row in one statement
/// (turns do not grow with the revoked session count), keeps the kept session's lookup, and never touches another organization.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class DeviceSessionRevocationRoundTripIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresIdentityStores _identity = null!;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _identity = new PostgresIdentityStores(_relayed);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task OwnPasswordChange_TurnsDoNotGrowWithRevokedSessionCount()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("dr-few", 1).ConfigureAwait(true);
        List<DeviceSessionRecord> few = await this.SignInAsync(organization, members[0], 2).ConfigureAwait(true);
        (OrganizationId organizationMany, List<MemberId> membersMany) = await _harness.SeedOrganizationAsync("dr-many", 1).ConfigureAwait(true);
        List<DeviceSessionRecord> many = await this.SignInAsync(organizationMany, membersMany[0], 7).ConfigureAwait(true);

        // Warm-up on a throwaway member so both measurements run against the same connection and statement state.
        (OrganizationId warmOrganization, List<MemberId> warmMembers) = await _harness.SeedOrganizationAsync("dr-warm", 1).ConfigureAwait(true);
        List<DeviceSessionRecord> warm = await this.SignInAsync(warmOrganization, warmMembers[0], 2).ConfigureAwait(true);
        _ = await this.RevokeOthersAsync(warmOrganization, warmMembers[0], warm[0].Id).ConfigureAwait(true);

        _relay.Reset();
        _ = await this.RevokeOthersAsync(organization, members[0], few[0].Id).ConfigureAwait(true);
        int turnsFew = _relay.Turns;

        _relay.Reset();
        _ = await this.RevokeOthersAsync(organizationMany, membersMany[0], many[0].Id).ConfigureAwait(true);
        int turnsMany = _relay.Turns;

        Assert.True(turnsFew > 0);
        Assert.Equal(turnsFew, turnsMany);
    }

    [Fact]
    public async Task OwnPasswordChange_DeletesEveryRevokedTokenLookup_KeepsTheKeptOne()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("dr-del", 1).ConfigureAwait(true);
        List<DeviceSessionRecord> sessions = await this.SignInAsync(organization, members[0], 4).ConfigureAwait(true);

        IReadOnlyList<DeviceSessionId> revoked = await this
            .RevokeOthersAsync(organization, members[0], sessions[0].Id)
            .ConfigureAwait(true);

        Assert.Equal(3, revoked.Count);
        Assert.Equal(1, await this.LookupCountAsync(organization, sessions[0].Id).ConfigureAwait(true));
        for (int i = 1; i < sessions.Count; i++)
        {
            Assert.Equal(0, await this.LookupCountAsync(organization, sessions[i].Id).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task OwnPasswordChange_DoesNotTouchOtherOrganizationLookups()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("dr-iso-a", 1).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers) = await _harness.SeedOrganizationAsync("dr-iso-b", 1).ConfigureAwait(true);
        List<DeviceSessionRecord> sessions = await this.SignInAsync(organization, members[0], 3).ConfigureAwait(true);
        List<DeviceSessionRecord> otherSessions = await this.SignInAsync(other, otherMembers[0], 3).ConfigureAwait(true);

        _ = await this
            .RevokeOthersAsync(organization, members[0], sessions[0].Id)
            .ConfigureAwait(true);

        foreach (DeviceSessionRecord session in otherSessions)
        {
            Assert.Equal(1, await this.LookupCountAsync(other, session.Id).ConfigureAwait(true));
        }
    }

    // Revoking the other sessions is part of the member's own password change.
    private async Task<IReadOnlyList<DeviceSessionId>> RevokeOthersAsync(OrganizationId organization, MemberId member, DeviceSessionId kept)
    {
        MemberRecord verified = (await _harness.Identity.Members.GetMemberAsync(organization, member).ConfigureAwait(false))!;
        IReadOnlyList<DeviceSessionId>? revoked = await _identity.Sessions
            .ChangeOwnPasswordAsync(
                organization,
                verified,
                "changed-" + Guid.NewGuid(),
                kept,
                SessionRevokeReason.AdminRevoked,
                _harness.Now,
                AuditLogEntry.Create(organization, member, AuditAction.PasswordChanged, _harness.Now, targetMemberId: member))
            .ConfigureAwait(false);
        Assert.NotNull(revoked);
        return revoked;
    }

    private async Task<List<DeviceSessionRecord>> SignInAsync(OrganizationId organization, MemberId member, int count)
    {
        List<DeviceSessionRecord> sessions = [];
        for (int i = 0; i < count; i++)
        {
            (_, byte[] hash) = SessionToken.Mint();
            DeviceSessionRecord session = DeviceSessionRecord.CreateNew(organization, member, Guid.NewGuid(), "TestDevice" + i, hash, _harness.Now, SignInRules.Default);
            _ = await _harness.Identity.Sessions.CompletePasswordSignInAsync(
                organization,
                (await _harness.Identity.Members.GetMemberAsync(organization, member).ConfigureAwait(false))!,
                session,
                AuditLogEntry.Create(organization, member, AuditAction.PasswordSignInSucceeded, _harness.Now, targetMemberId: member, targetSessionId: session.Id), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
            sessions.Add(session);
        }

        return sessions;
    }

    private Task<long> LookupCountAsync(OrganizationId organization, DeviceSessionId session)
        => _harness.AdminScalarAsync<long>(
            "SELECT count(*) FROM device_session_token_lookup WHERE organization_id = $1 AND session_id = $2",
            organization.Value,
            session.Value);
}
