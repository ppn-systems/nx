// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Proves on PostgreSQL that a role edit / delete refreshes every holder with a number of client-to-server turns that does not
/// depend on the number of holders, persists the same summaries and epochs as before, and stays inside one organization.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class RoleChangeRefreshRoundTripIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresIdentityStores _identity = null!;
    private RoleChangeHarness.RecordingRealtime _realtime = null!;
    private OrganizationRbacService _rbac = null!;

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
        _realtime = new RoleChangeHarness.RecordingRealtime();
        MemberPermissionResolver resolver = new(_identity.Roles, _identity.RoleBatch, _identity.Members, _realtime, _harness.Time);
        _rbac = new OrganizationRbacService(_identity.Roles, _identity.Members, resolver, _realtime, _harness.Time);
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
    public async Task UpsertExistingRole_TurnCountIsIndependentOfHolders_AndPersistsEpochAndSummaries()
    {
        Scenario small = await this.SeedAsync("rt-up5", 5).ConfigureAwait(true);
        Scenario large = await this.SeedAsync("rt-up25", 25).ConfigureAwait(true);
        Scenario bystander = await this.SeedAsync("rt-by", 3).ConfigureAwait(true);

        // Warm-up edits so both organizations are measured against the same statement state.
        await this.EditAsync(small, Permissions.ChatMessagePost).ConfigureAwait(true);
        await this.EditAsync(large, Permissions.ChatMessagePost).ConfigureAwait(true);

        List<(int Epoch, short Role, int Caps)> bystanderBefore = await this.RowsAsync(bystander.Holders).ConfigureAwait(true);
        List<(int Epoch, short Role, int Caps)> beforeLarge = await this.RowsAsync(large.Holders).ConfigureAwait(true);
        _realtime.Pushes.Clear();

        _relay.Reset();
        await this.EditAsync(small, Permissions.ChatMentionAll).ConfigureAwait(true);
        int smallTurns = _relay.Turns;

        _relay.Reset();
        await this.EditAsync(large, Permissions.ChatMentionAll).ConfigureAwait(true);
        int largeTurns = _relay.Turns;

        Assert.True(smallTurns > 0);
        Assert.Equal(smallTurns, largeTurns);

        List<(int Epoch, short Role, int Caps)> afterLarge = await this.RowsAsync(large.Holders).ConfigureAwait(true);
        List<RoleChangeHarness.Push> largePushes = [.. _realtime.Pushes.Where(p => p.Org == large.Org)];
        Assert.Equal(25, largePushes.Count);
        for (int i = 0; i < large.Holders.Count; i++)
        {
            RoleChangeHarness.Push push = largePushes.Single(p => p.Member == large.Holders[i]);
            Assert.Equal(beforeLarge[i].Epoch + 1, afterLarge[i].Epoch);
            Assert.Equal(afterLarge[i].Epoch, push.Epoch);
            Assert.Equal((short)push.Set.ToSummaryRole(), afterLarge[i].Role);
            Assert.Equal((int)push.Set.ToSummaryCapabilities(), afterLarge[i].Caps);
        }

        Assert.Equal(bystanderBefore, await this.RowsAsync(bystander.Holders).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteRole_TurnCountIsIndependentOfHolders_AndHoldersOfOnlyThatRoleGetEmptySummaries()
    {
        Scenario small = await this.SeedAsync("rt-de5", 5).ConfigureAwait(true);
        Scenario large = await this.SeedAsync("rt-de25", 25).ConfigureAwait(true);

        foreach (Scenario s in new[] { small, large })
        {
            await this.UpsertAsync(s, "warm", [Permissions.ChatMessagePost]).ConfigureAwait(true);
            await this.UpsertAsync(s, "temp", [Permissions.ChatMessagePost]).ConfigureAwait(true);
            await this.AssignAsync(s, "warm", s.Holders).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await _rbac.DeleteCustomRoleAsync(s.Owner, "warm").ConfigureAwait(true));
            await this.AssignAsync(s, "temp", s.Holders).ConfigureAwait(true);
        }

        List<(int Epoch, short Role, int Caps)> before = await this.RowsAsync(large.Holders).ConfigureAwait(true);
        _realtime.Pushes.Clear();

        _relay.Reset();
        Assert.Equal(OpStatus.Ok, await _rbac.DeleteCustomRoleAsync(small.Owner, "temp").ConfigureAwait(true));
        int smallTurns = _relay.Turns;

        _relay.Reset();
        Assert.Equal(OpStatus.Ok, await _rbac.DeleteCustomRoleAsync(large.Owner, "temp").ConfigureAwait(true));
        int largeTurns = _relay.Turns;

        Assert.True(smallTurns > 0);
        Assert.Equal(smallTurns, largeTurns);

        List<(int Epoch, short Role, int Caps)> after = await this.RowsAsync(large.Holders).ConfigureAwait(true);
        for (int i = 0; i < large.Holders.Count; i++)
        {
            Assert.Equal(before[i].Epoch + 1, after[i].Epoch);
            Assert.Equal((short)EffectivePermissionSet.Empty.ToSummaryRole(), after[i].Role);
            Assert.Equal((int)EffectivePermissionSet.Empty.ToSummaryCapabilities(), after[i].Caps);
        }
    }

    [Fact]
    public async Task ListMemberRoleAssignmentsForMembers_SessionPinnedToOtherOrganization_ReturnsNothing()
    {
        Scenario a = await this.SeedAsync("rt-rls-a", 3).ConfigureAwait(true);
        Scenario b = await this.SeedAsync("rt-rls-b", 1).ConfigureAwait(true);

        IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)> own = await _identity.RoleBatch
            .ListMemberRoleAssignmentsForMembersAsync(a.Org, a.Holders).ConfigureAwait(true);
        IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)> foreign = await _identity.RoleBatch
            .ListMemberRoleAssignmentsForMembersAsync(b.Org, a.Holders).ConfigureAwait(true);

        Assert.Equal(3, own.Count);
        Assert.Empty(foreign);

        IReadOnlyList<(MemberId MemberId, int PermissionEpoch)> updated = await _identity.RoleBatch
            .UpdateMemberRoleSummariesAndBumpEpochAsync(
                b.Org,
                [new MemberRoleSummaryUpdate(a.Holders[0], OrganizationRole.Member, OrganizationCapabilities.None)]).ConfigureAwait(true);
        Assert.Empty(updated);
    }

    [Fact]
    public async Task UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements()
    {
        Scenario s = await this.SeedAsync("rt-chunk", 1).ConfigureAwait(true);
        MemberRoleSummaryUpdate real = new(s.Holders[0], OrganizationRole.Member, OrganizationCapabilities.None);

        List<MemberRoleSummaryUpdate> many = [real];
        for (int i = 0; i < 500; i++)
        {
            many.Add(new MemberRoleSummaryUpdate(MemberId.NewVersion7(), OrganizationRole.Member, OrganizationCapabilities.None));
        }

        // Warm both shapes past the auto-prepare threshold so every statement is already prepared before any measurement.
        for (int i = 0; i < PostgresDataSourceOptions.Default.AutoPrepareMinUsages + 1; i++)
        {
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, many).ConfigureAwait(true);
        }

        int connectionsBefore = _relay.ConnectionsAccepted;

        _relay.Reset();
        _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
        int oneChunk = _relay.Exchanges;
        int oneChunkTurns = _relay.Turns;
        string oneTrace = _relay.Trace;

        _relay.Reset();
        IReadOnlyList<(MemberId MemberId, int PermissionEpoch)> result = await _identity.RoleBatch
            .UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, many).ConfigureAwait(true);
        int twoChunks = _relay.Exchanges;
        int twoChunksTurns = _relay.Turns;
        string twoTrace = _relay.Trace;

        int connectionsAfter = _relay.ConnectionsAccepted;
        string message = $"oneChunk={oneChunk} (turns {oneChunkTurns}), twoChunks={twoChunks} (turns {twoChunksTurns}), "
            + $"connections {connectionsBefore}->{connectionsAfter}; one: {oneTrace}; two: {twoTrace}";

        Assert.True(oneChunk > 0, message);
        Assert.True(connectionsAfter == connectionsBefore, message);
        Assert.True(twoChunks == oneChunk * 2, message);
        _ = Assert.Single(result);
    }

    [Fact]
    public async Task TempDiagnostic110()
    {
        System.Text.StringBuilder report = new();
        int turnsMismatch = 0, newFail = 0, oldFail = 0;
        for (int iter = 0; iter < 50; iter++)
        {
            Scenario s = await this.SeedAsync("rt-d" + iter, 1).ConfigureAwait(true);
            MemberRoleSummaryUpdate real = new(s.Holders[0], OrganizationRole.Member, OrganizationCapabilities.None);
            List<MemberRoleSummaryUpdate> many = [real];
            for (int i = 0; i < 500; i++)
            {
                many.Add(new MemberRoleSummaryUpdate(MemberId.NewVersion7(), OrganizationRole.Member, OrganizationCapabilities.None));
            }

            // OLD shape: single warm-up of [real] only.
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
            int c0 = _relay.ConnectionsAccepted;
            _relay.Reset();
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
            int o1 = _relay.Turns, e1 = _relay.Exchanges; string t1 = _relay.Trace;
            _relay.Reset();
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, many).ConfigureAwait(true);
            int o2 = _relay.Turns, e2 = _relay.Exchanges; string t2 = _relay.Trace;
            int c1 = _relay.ConnectionsAccepted;
            bool oldBad = o2 != o1 * 2;
            bool exBad = e2 != e1 * 2;
            if (oldBad) { oldFail++; }
            if (o1 != e1 || o2 != e2) { turnsMismatch++; }
            if (oldBad || exBad || o1 != e1 || o2 != e2 || c1 != c0)
            {
                _ = report.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"iter {iter} OLD turns {o1}/{o2} exchanges {e1}/{e2} conn {c0}->{c1}\n  one: {t1}\n  two: {t2}");
            }

            // NEW shape: warm both, then measure.
            for (int i = 0; i < 6; i++)
            {
                _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
                _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, many).ConfigureAwait(true);
            }

            int d0 = _relay.ConnectionsAccepted;
            _relay.Reset();
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, [real]).ConfigureAwait(true);
            int n1 = _relay.Exchanges, nt1 = _relay.Turns; string u1 = _relay.Trace;
            _relay.Reset();
            _ = await _identity.RoleBatch.UpdateMemberRoleSummariesAndBumpEpochAsync(s.Org, many).ConfigureAwait(true);
            int n2 = _relay.Exchanges, nt2 = _relay.Turns; string u2 = _relay.Trace;
            if (n2 != n1 * 2 || _relay.ConnectionsAccepted != d0)
            {
                newFail++;
                _ = report.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"iter {iter} NEW FAIL exchanges {n1}/{n2} turns {nt1}/{nt2}\n  one: {u1}\n  two: {u2}");
            }
            else if (nt1 != n1 || nt2 != n2)
            {
                _ = report.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"iter {iter} NEW ok but turns differ exchanges {n1}/{n2} turns {nt1}/{nt2}");
            }
        }

        Assert.Fail($"DIAG110 oldTurnsFail={oldFail} turnsVsExchangesMismatch={turnsMismatch} newFail={newFail}\n{report}");
    }

    private async Task<Scenario> SeedAsync(string prefix, int holders)
    {
        (OrganizationId org, List<MemberId> members) = await _harness.SeedOrganizationAsync(prefix, holders).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(org).ConfigureAwait(false);
        OrganizationRoleDefinition ownerRole = roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug);
        RequestContext owner = new(
            org,
            members[0],
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([ownerRole]),
            1,
            1UL,
            System.Threading.CancellationToken.None);
        Scenario s = new(org, members, owner);

        await this.UpsertAsync(s, "support", [Permissions.ChatMessagePost]).ConfigureAwait(false);
        await this.AssignAsync(s, "support", members).ConfigureAwait(false);
        return s;
    }

    private async Task UpsertAsync(Scenario s, string slug, string[] permissions)
    {
        UpsertCustomRoleOutcome outcome = await _rbac.UpsertCustomRoleAsync(
            s.Owner,
            new UpsertCustomRoleCommand { Slug = slug, DisplayName = slug, Priority = 50, Permissions = permissions }).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
    }

    private Task EditAsync(Scenario s, string permission) => this.UpsertAsync(s, "support", [Permissions.ChatMessagePost, permission]);

    private async Task AssignAsync(Scenario s, string slug, IReadOnlyList<MemberId> members)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(s.Org).ConfigureAwait(false);
        RoleId roleId = roles.Single(r => r.Slug == slug).Id;
        for (int i = 0; i < members.Count; i++)
        {
            _ = await _harness.Identity.Roles.SetMemberRolesAsync(
                s.Org,
                members[i],
                [new MemberRoleAssignment(roleId, null)],
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                keepsOwnerRole: true,
                _harness.Now,
                AuditLogEntry.Create(s.Org, s.Owner.MemberId, AuditAction.MemberRolesUpdated, _harness.Now, targetMemberId: members[i])).ConfigureAwait(false);
        }
    }

    private async Task<List<(int Epoch, short Role, int Caps)>> RowsAsync(IReadOnlyList<MemberId> members)
    {
        List<(int Epoch, short Role, int Caps)> rows = [];
        for (int i = 0; i < members.Count; i++)
        {
            List<object?[]> r = await _harness.AdminRowsAsync(
                "SELECT permission_epoch, organization_role, capabilities FROM member WHERE id = $1;",
                members[i].Value).ConfigureAwait(false);
            object?[] row = Assert.Single(r);
            rows.Add((Convert.ToInt32(row[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToInt16(row[1], System.Globalization.CultureInfo.InvariantCulture), Convert.ToInt32(row[2], System.Globalization.CultureInfo.InvariantCulture)));
        }

        return rows;
    }

    private sealed record Scenario(OrganizationId Org, List<MemberId> Holders, RequestContext Owner);
}
