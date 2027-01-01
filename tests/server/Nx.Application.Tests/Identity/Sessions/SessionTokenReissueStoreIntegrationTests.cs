// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Codec.Security.Primitives;
using Npgsql;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>Proves on PostgreSQL that a re-issue touches the session and writes its audit row in one transaction.</summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class SessionTokenReissueStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Reissue_TouchesTheSession_AndWritesTheAuditRow()
    {
        Seeded s = await this.SeedAsync("reissue").ConfigureAwait(true);
        DateTimeOffset later = _harness.Now.AddSeconds(30);

        bool recorded = await this.ReissueAsync(s, s.Organization, s.Session.TokenHash, Audit(s, later), later).ConfigureAwait(true);

        Assert.True(recorded);
        Assert.Equal(later, (await this.ReadAsync(s).ConfigureAwait(true)).LastSeenAt);
        Assert.Equal(1, await this.RowsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reissue_OtherOrganizationOrStaleHash_WritesNothing()
    {
        Seeded s = await this.SeedAsync("reissue-none").ConfigureAwait(true);
        (OrganizationId other, _) = await _harness.SeedOrganizationAsync("reissue-other", 1).ConfigureAwait(true);
        DateTimeOffset later = _harness.Now.AddSeconds(30);
        (_, byte[] staleHash) = SessionToken.Mint();

        Assert.False(await this.ReissueAsync(s, other, s.Session.TokenHash, Audit(s, later), later).ConfigureAwait(true));
        Assert.False(await this.ReissueAsync(s, s.Organization, staleHash, Audit(s, later), later).ConfigureAwait(true));

        Assert.Equal(s.Session.LastSeenAt, (await this.ReadAsync(s).ConfigureAwait(true)).LastSeenAt);
        Assert.Equal(0, await this.RowsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reissue_AuditRowRefused_LeavesTheSessionAsItWas()
    {
        Seeded s = await this.SeedAsync("reissue-fail").ConfigureAwait(true);
        DateTimeOffset later = _harness.Now.AddSeconds(30);
        AuditLogEntry audit = Audit(s, later);
        Assert.True(await this.ReissueAsync(s, s.Organization, s.Session.TokenHash, audit, later).ConfigureAwait(true));
        DeviceSessionRecord before = await this.ReadAsync(s).ConfigureAwait(true);

        // The same row id again is refused by the database.
        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ReissueAsync(s, s.Organization, s.Session.TokenHash, audit, later.AddSeconds(10))).ConfigureAwait(true);

        DeviceSessionRecord after = await this.ReadAsync(s).ConfigureAwait(true);
        Assert.Equal(before.LastSeenAt, after.LastSeenAt);
        Assert.Equal(before.IdleExpiresAt, after.IdleExpiresAt);
        Assert.True(BitwiseOperations.FixedTimeEquals(before.TokenHash, after.TokenHash));
        Assert.Equal(1, await this.RowsAsync(s).ConfigureAwait(true));
    }

    private static AuditLogEntry Audit(Seeded s, DateTimeOffset now)
        => AuditLogEntry.Create(s.Organization, s.Member, AuditAction.SessionTokenReissued, now, targetMemberId: s.Member, targetSessionId: s.Session.Id);

    private Task<bool> ReissueAsync(Seeded s, OrganizationId organization, byte[] hash, AuditLogEntry audit, DateTimeOffset now)
        => _harness.Identity.Sessions.TouchDeviceSessionForReissueAsync(organization, s.Session.Id, hash, now, now.AddDays(30), audit);

    private async Task<DeviceSessionRecord> ReadAsync(Seeded s)
        => (await _harness.Identity.Sessions.GetDeviceSessionAsync(s.Organization, s.Session.Id).ConfigureAwait(false))!;

    private Task<long> RowsAsync(Seeded s)
        => _harness.AdminScalarAsync<long>(
            "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = 49;",
            s.Organization.Value);

    private async Task<Seeded> SeedAsync(string slug)
    {
        (OrganizationId organization, System.Collections.Generic.List<MemberId> members) = await _harness.SeedOrganizationAsync(slug, 1).ConfigureAwait(false);
        MemberRecord member = (await _harness.Identity.Members.GetMemberAsync(organization, members[0]).ConfigureAwait(false))!;
        (_, byte[] hash) = SessionToken.Mint();
        DeviceSessionRecord session = DeviceSessionRecord.CreateNew(organization, members[0], Guid.NewGuid(), "Phone", hash, _harness.Now, SignInRules.Default);
        Assert.NotNull(await _harness.Identity.Sessions.CompletePasswordSignInAsync(
            organization,
            member,
            session,
            AuditLogEntry.Create(organization, members[0], AuditAction.PasswordSignInSucceeded, _harness.Now), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false));
        return new Seeded(organization, members[0], session);
    }

    private sealed record Seeded(OrganizationId Organization, MemberId Member, DeviceSessionRecord Session);
}
#pragma warning restore CA1001
