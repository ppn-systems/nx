// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Application.Identity.Roles;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>
/// Proves on PostgreSQL that no change of roles or assignments commits between the read and the write of a summary refresh.
/// A statement trigger holds the refresh's write open, after its reads and before it locks any member row.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MemberPermissionRefreshRaceIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    private SendPathHarness _harness = null!;
    private RoleChangeHarness.RecordingRealtime _realtime = null!;
    private MemberPermissionResolver _resolver = null!;
    private OrganizationRbacService _rbac = null!;
    private RequestContext _owner;
    private MemberId _member;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _realtime = new RoleChangeHarness.RecordingRealtime();
        _resolver = new MemberPermissionResolver(
            _harness.Identity.Roles, _harness.Identity.RoleBatch, _harness.Identity.Members, _realtime, _harness.Time);
        _rbac = new OrganizationRbacService(_harness.Identity.Roles, _harness.Identity.Members, _resolver, _realtime, _harness.Time);

        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("race", 2).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
        _owner = new RequestContext(
            organization,
            members[0],
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]),
            1,
            1UL,
            System.Threading.CancellationToken.None);
        _member = members[1];
        Assert.Equal(OpStatus.Ok, await _rbac.SetMemberRolesAsync(_owner, _member, [SystemRoleCatalog.AdminSlug]).ConfigureAwait(false));
        _realtime.Pushes.Clear();

        // Only the first UPDATE of member after this waits for the gate.
        await _harness.ExecAdminAsync(
            """
            CREATE SEQUENCE nx_test_gate;
            CREATE FUNCTION nx_test_gate() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
            BEGIN
                IF nextval('nx_test_gate') = 1 THEN
                    PERFORM pg_advisory_xact_lock(481);
                END IF;
                RETURN NULL;
            END
            $$;
            CREATE TRIGGER nx_test_gate BEFORE UPDATE ON member FOR EACH STATEMENT EXECUTE FUNCTION nx_test_gate();
            """).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task DemotionWhileARefreshIsBetweenReadAndWrite_LeavesTheReducedSummaryEpochAndPermissions()
    {
        int epochBefore = (await this.RowAsync().ConfigureAwait(true)).Epoch;

        _ = await this.RunBehindAHeldRefreshAsync(
            async () => Assert.Equal(
                OpStatus.Ok,
                await _rbac.SetMemberRolesAsync(_owner, _member, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(false))).ConfigureAwait(true);

        (int epoch, OrganizationRole role) = await this.RowAsync().ConfigureAwait(true);
        Assert.Equal(OrganizationRole.Member, role);
        Assert.Equal(epochBefore + 2, epoch);
        RoleChangeHarness.Push latest = _realtime.Pushes.MaxBy(static p => p.Epoch)!;
        Assert.Equal(epoch, latest.Epoch);
        Assert.Equal([SystemRoleCatalog.MemberSlug], [.. latest.Set.RoleSlugs]);
    }

    [Fact]
    public async Task RoleCatalogWrite_WaitsForARefreshThatHasReadTheCatalog()
    {
        bool committedDuringTheRefresh = await this.RunBehindAHeldRefreshAsync(
            () => _rbac.UpsertOrganizationRoleAsync(
                _owner,
                new UpsertOrganizationRoleCommand
                {
                    Slug = "support",
                    DisplayName = "Support",
                    Priority = 50,
                    Permissions = [Permissions.ChatMessagePost],
                })).ConfigureAwait(true);

        Assert.False(committedDuringTheRefresh);
    }

    [Fact]
    public async Task RoleDelete_WaitsForARefreshThatHasReadTheCatalog()
    {
        // Nobody holds the role, so the delete has no holder to refresh: only its own lock can make it wait.
        UpsertOrganizationRoleOutcome upsert = await _rbac.UpsertOrganizationRoleAsync(
            _owner,
            new UpsertOrganizationRoleCommand
            {
                Slug = "unused",
                DisplayName = "Unused",
                Priority = 50,
                Permissions = [Permissions.ChatMessagePost],
            }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, upsert.Status);
        await _harness.ExecAdminAsync("ALTER SEQUENCE nx_test_gate RESTART;").ConfigureAwait(true);

        bool committedDuringTheRefresh = await this.RunBehindAHeldRefreshAsync(
            async () => Assert.Equal(OpStatus.Ok, await _rbac.DeleteCurrentRoleAsync(_owner, "unused").ConfigureAwait(false))).ConfigureAwait(true);

        Assert.False(committedDuringTheRefresh);
    }

    // Holds a refresh of the member between its reads and its write, starts the change, and lets the refresh go once the
    // change has either completed or is waiting for a lock. Returns whether it completed while the refresh was held.
    private async Task<bool> RunBehindAHeldRefreshAsync(Func<Task> change)
    {
        NpgsqlConnection gate = await _harness.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (gate.ConfigureAwait(false))
        {
            using (NpgsqlCommand hold = new("SELECT pg_advisory_lock(481);", gate))
            {
                _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            Task refresh = _resolver.RefreshMembersPermissionsAsync(_owner.OrganizationId, [_member]);
            await this.WaitForWaitersAsync(1, refresh).ConfigureAwait(false);
            Task changing = change();
            await this.WaitForWaitersAsync(2, changing).ConfigureAwait(false);
            bool completed = changing.IsCompleted;

            using (NpgsqlCommand release = new("SELECT pg_advisory_unlock(481);", gate))
            {
                _ = await release.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await refresh.WaitAsync(s_timeout).ConfigureAwait(false);
            await changing.WaitAsync(s_timeout).ConfigureAwait(false);
            return completed;
        }
    }

    private async Task WaitForWaitersAsync(int count, Task unlessCompleted)
    {
        DateTime deadline = DateTime.UtcNow + s_timeout;
        while (!unlessCompleted.IsCompleted
            && await _harness.AdminScalarAsync<long>(
                """
                SELECT count(*) FROM pg_locks
                WHERE locktype = 'advisory' AND NOT granted
                  AND database = (SELECT oid FROM pg_database WHERE datname = current_database());
                """).ConfigureAwait(false) < count)
        {
            Assert.True(DateTime.UtcNow < deadline, "No lock waiter appeared.");
            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    private async Task<(int Epoch, OrganizationRole Role)> RowAsync()
    {
        List<object?[]> rows = await _harness.AdminRowsAsync(
            "SELECT permission_epoch, organization_role FROM member WHERE id = $1;", _member.Value).ConfigureAwait(false);
        object?[] row = Assert.Single(rows);
        return (Convert.ToInt32(row[0], System.Globalization.CultureInfo.InvariantCulture),
            (OrganizationRole)Convert.ToByte(row[1], System.Globalization.CultureInfo.InvariantCulture));
    }
}
