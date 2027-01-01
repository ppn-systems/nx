// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>
/// Proves on PostgreSQL that a role write is never based on a catalog that is no longer committed: a rival commits after
/// the service has read the catalog and before the store writes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RoleCatalogRaceIntegrationTests : IAsyncLifetime
{
    private const string Extra = Permissions.OrganizationSessionRevokeAny;

    private SendPathHarness _harness = null!;
    private RivalRoleStore _store = null!;
    private OrganizationRbacService _rbac = null!;
    private OrganizationRbacService _rival = null!;
    private MemberAccountService _accounts = null!;
    private RequestContext _owner;
    private RequestContext _admin;
    private MemberId _target;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new RivalRoleStore(_harness.Identity.Roles);
        _rbac = this.Rbac(_store);
        _rival = this.Rbac(_harness.Identity.Roles);
        _accounts = new MemberAccountService(
            _harness.Identity.Members,
            _harness.Identity.Credentials,
            _store,
            _harness.Identity.Sessions,
            new RoleChangeHarness.RecordingRealtime(),
            _harness.Time,
            new InMemoryStorageObjectStore(),
            new InMemoryPushDeviceRegistry(),
            _harness.Identity.Organizations);

        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("catalog", 3).ConfigureAwait(false);
        _target = members[2];
        IReadOnlyList<OrganizationRoleDefinition> roles = await _rival.ListRolesAsync(Context(organization, members[0], [])).ConfigureAwait(false);
        _owner = Context(organization, members[0], [Named(roles, SystemRoleCatalog.OwnerSlug)]);
        Assert.Equal(OpStatus.Ok, await _rival.SetMemberRolesAsync(_owner, _target, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(false));

        // Outranks the target and the roles below, and does not hold Extra.
        _admin = Context(
            organization,
            MemberId.NewVersion7(),
            [
                Named(roles, SystemRoleCatalog.MemberSlug),
                Named(roles, SystemRoleCatalog.MemberSlug) with
                {
                    Id = RoleId.NewVersion7(),
                    Slug = "lesser-admin",
                    Priority = 150,
                    Permissions = [Permissions.OrganizationRoleManage, Permissions.OrganizationRoleAssign, Permissions.OrganizationMemberCreate],
                    Inherits = [],
                },
            ]);

        await this.SaveAsync(_rival, _owner, "role-a", 10, [Permissions.ChatMessagePost]).ConfigureAwait(false);
        await this.SaveAsync(_rival, _owner, "role-b", 20, [Permissions.ChatMessagePost], "role-a").ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task PermissionAddedToAParent_WhileALesserAdminSavesTheChild_IsForbidden()
    {
        OrganizationRoleDefinition before = await this.RoleAsync("role-b").ConfigureAwait(true);
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-a", 10, [Permissions.ChatMessagePost, Extra]));

        UpsertOrganizationRoleOutcome outcome = await this.UpsertAsync(_rbac, _admin, "role-b", 20, [Permissions.ChatMessagePost], "role-a").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Equal(before.Revision, (await this.RoleAsync("role-b").ConfigureAwait(true)).Revision);
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.CustomRoleUpserted).ConfigureAwait(true));
        Assert.Equal(2, _store.Reads);
    }

    [Fact]
    public async Task PermissionAddedToAParent_WhileALesserAdminGivesTheChild_IsForbidden()
    {
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-a", 10, [Permissions.ChatMessagePost, Extra]));

        OpStatus status = await _rbac.SetMemberRolesAsync(_admin, _target, ["role-b"]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal([SystemRoleCatalog.MemberSlug], await this.GrantsAsync(_target).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task PermissionAddedToARoleOfTheTarget_WhileALesserAdminTakesItAway_IsForbidden()
    {
        Assert.Equal(OpStatus.Ok, await _rival.SetMemberRolesAsync(_owner, _target, ["role-b"]).ConfigureAwait(true));
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-a", 10, [Permissions.ChatMessagePost, Extra]));

        OpStatus status = await _rbac.SetMemberRolesAsync(_admin, _target, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal(["role-b"], await this.GrantsAsync(_target).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task PermissionAddedToAParent_WhileALesserAdminProvisionsWithTheChild_IsForbidden()
    {
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-a", 10, [Permissions.ChatMessagePost, Extra]));

        ProvisionMemberOutcome outcome = await this.ProvisionAsync(_admin, "role-b").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Null(await _harness.Identity.Members.FindMemberByEmailAsync(_admin.OrganizationId, "new@catalog.vn").ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.MemberProvisioned).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoRolesMadeParentsOfEachOther_TheSecondIsInvalid_AndNoCycleIsStored()
    {
        await this.SaveAsync(_rival, _owner, "role-c", 30, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-c", 30, [Permissions.ChatMessagePost], "role-a"));

        UpsertOrganizationRoleOutcome outcome = await this.UpsertAsync(_rbac, _owner, "role-a", 10, [Permissions.ChatMessagePost], "role-c").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Empty((await this.RoleAsync("role-a").ConfigureAwait(true)).Inherits);
        Assert.Equal(["role-a"], (await this.RoleAsync("role-c").ConfigureAwait(true)).Inherits);
    }

    [Fact]
    public async Task RoleDeleted_WhileAnotherStartsToInheritIt_IsAConflict_AndTheRoleStays()
    {
        await this.SaveAsync(_rival, _owner, "role-c", 30, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        await this.SaveAsync(_rival, _owner, "role-d", 30, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        OrganizationRoleDefinition parent = await this.RoleAsync("role-c").ConfigureAwait(true);
        _store.Once(() => this.SaveAsync(_rival, _owner, "role-d", 30, [Permissions.ChatMessagePost], "role-c"));

        OpStatus status = await _rbac.DeleteOrganizationRoleAsync(_owner, "role-c", parent.Revision).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Equal(parent.Revision, (await this.RoleAsync("role-c").ConfigureAwait(true)).Revision);
        Assert.Equal(0L, await this.AuditCountAsync(_owner, AuditAction.CustomRoleDeleted).ConfigureAwait(true));
    }

    [Fact]
    public async Task ParentDeleted_WhileARoleIsSavedInheritingIt_IsInvalid_AndNoMissingParentIsStored()
    {
        await this.SaveAsync(_rival, _owner, "role-c", 30, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        await this.SaveAsync(_rival, _owner, "role-d", 30, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        _store.Once(async () => Assert.Equal(OpStatus.Ok, await _rival.DeleteCurrentRoleAsync(_owner, "role-c").ConfigureAwait(false)));

        UpsertOrganizationRoleOutcome outcome = await this.UpsertAsync(_rbac, _owner, "role-d", 30, [Permissions.ChatMessagePost], "role-c").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Empty((await this.RoleAsync("role-d").ConfigureAwait(true)).Inherits);
    }

    [Fact]
    public async Task RivalThatDoesNotMatterToTheDecision_IsDecidedAgain_AndWritten()
    {
        _store.Once(() => this.SaveAsync(_rival, _owner, "unrelated", 5, [Permissions.ChatMessagePost]));

        ProvisionMemberOutcome outcome = await this.ProvisionAsync(_admin, "role-b").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(["role-b"], await this.GrantsAsync(outcome.MemberId).ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditCountAsync(_admin, AuditAction.MemberProvisioned).ConfigureAwait(true));
        Assert.Equal(2, _store.Reads);
    }

    [Fact]
    public async Task TwoRolesCreatedAtOnceForTheLastPlace_OneIsAConflict_AndTheLimitHolds()
    {
        // The arrangement holds two custom roles; fill up to one below the limit.
        for (int i = 3; i < RoleAuthorizationPolicy.MaxCustomRoles; i++)
        {
            await this.SaveAsync(_rival, _owner, $"filler-{i}", 5, [Permissions.ChatMessagePost]).ConfigureAwait(true);
        }

        _store.Once(() => this.SaveAsync(_rival, _owner, "first", 5, [Permissions.ChatMessagePost]));

        UpsertOrganizationRoleOutcome outcome = await this.UpsertAsync(_rbac, _owner, "second", 5, [Permissions.ChatMessagePost]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, outcome.Status);
        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(_owner.OrganizationId).ConfigureAwait(true);
        Assert.Equal(RoleAuthorizationPolicy.MaxCustomRoles, roles.Count(static r => !r.IsSystem));
    }

    [Theory]
    [InlineData("upsert")]
    [InlineData("delete")]
    [InlineData("assign")]
    [InlineData("provision")]
    public async Task RivalThatChangesTheCatalogEveryTime_EndsStaleAfterThreeTries(string write)
    {
        OrganizationRoleDefinition child = await this.RoleAsync("role-b").ConfigureAwait(true);
        int rivals = 0;
        _store.EveryTime(() => this.SaveAsync(_rival, _owner, $"rival-{++rivals}", 5, [Permissions.ChatMessagePost]));

        OpStatus status = write switch
        {
            "upsert" => (await this.UpsertAsync(_rbac, _owner, "role-b", 20, [Permissions.ChatMentionAll]).ConfigureAwait(true)).Status,
            "delete" => await _rbac.DeleteOrganizationRoleAsync(_owner, "role-b", child.Revision).ConfigureAwait(true),
            "assign" => await _rbac.SetMemberRolesAsync(_admin, _target, ["role-b"]).ConfigureAwait(true),
            _ => (await this.ProvisionAsync(_admin, "role-b").ConfigureAwait(true)).Status,
        };

        Assert.Equal(OpStatus.Stale, status);
        Assert.Equal(3, _store.Reads);
        Assert.Equal(child.Revision, (await this.RoleAsync("role-b").ConfigureAwait(true)).Revision);
        Assert.Equal([SystemRoleCatalog.MemberSlug], await this.GrantsAsync(_target).ConfigureAwait(true));
        Assert.Null(await _harness.Identity.Members.FindMemberByEmailAsync(_admin.OrganizationId, "new@catalog.vn").ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.MemberRolesUpdated).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_admin, AuditAction.MemberProvisioned).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(_owner, AuditAction.CustomRoleDeleted).ConfigureAwait(true));
        // Two from the arrangement and one per rival.
        Assert.Equal(5L, await this.AuditCountAsync(_owner, AuditAction.CustomRoleUpserted).ConfigureAwait(true));
    }

    [Fact]
    public async Task RoleChangeInAnotherOrganization_CausesNoRetry()
    {
        (OrganizationId other, List<MemberId> members) = await _harness.SeedOrganizationAsync("elsewhere", 1).ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> roles = await _rival.ListRolesAsync(Context(other, members[0], [])).ConfigureAwait(true);
        RequestContext otherOwner = Context(other, members[0], [Named(roles, SystemRoleCatalog.OwnerSlug)]);
        _store.EveryTime(() => this.SaveAsync(_rival, otherOwner, "theirs", 5, [Permissions.ChatMessagePost]));

        OpStatus status = await _rbac.SetMemberRolesAsync(_admin, _target, ["role-b"]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, _store.Reads);
    }

    private static RequestContext Context(OrganizationId organization, MemberId member, OrganizationRoleDefinition[] roles)
        => new(
            organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(roles),
            1,
            1UL,
            CancellationToken.None);

    private static OrganizationRoleDefinition Named(IReadOnlyList<OrganizationRoleDefinition> roles, string slug)
        => roles.Single(r => r.Slug == slug);

    private OrganizationRbacService Rbac(IOrganizationRoleStore store)
    {
        RoleChangeHarness.RecordingRealtime realtime = new();
        MemberPermissionResolver resolver = new(store, _harness.Identity.RoleBatch, _harness.Identity.Members, realtime, _harness.Time);
        return new OrganizationRbacService(store, _harness.Identity.Members, resolver, realtime, _harness.Time);
    }

    private async Task<UpsertOrganizationRoleOutcome> UpsertAsync(
        OrganizationRbacService service, RequestContext caller, string slug, short priority, string[] permissions, params string[] inherits)
    {
        OrganizationRoleDefinition? existing = (await _harness.Identity.Roles.ListOrganizationRolesAsync(caller.OrganizationId).ConfigureAwait(false))
            .SingleOrDefault(r => r.Slug == slug);
        return await service.UpsertOrganizationRoleAsync(
            caller,
            new UpsertOrganizationRoleCommand
            {
                Slug = slug,
                DisplayName = $"Role {slug}",
                Priority = priority,
                Permissions = permissions,
                Inherits = inherits,
                BaseRevision = existing?.Revision ?? 0,
            }).ConfigureAwait(false);
    }

    private async Task SaveAsync(
        OrganizationRbacService service, RequestContext caller, string slug, short priority, string[] permissions, params string[] inherits)
        => Assert.Equal(OpStatus.Ok, (await this.UpsertAsync(service, caller, slug, priority, permissions, inherits).ConfigureAwait(false)).Status);

    private Task<ProvisionMemberOutcome> ProvisionAsync(RequestContext caller, string role)
        => _accounts.ProvisionMemberAsync(
            caller,
            new ProvisionMemberCommand
            {
                Email = "new@catalog.vn",
                DisplayName = "New",
                InitialPassword = "Correct-Horse-9",
                RoleSlugs = [role],
            });

    private async Task<OrganizationRoleDefinition> RoleAsync(string slug)
        => Named(await _harness.Identity.Roles.ListOrganizationRolesAsync(_owner.OrganizationId).ConfigureAwait(false), slug);

    private async Task<string[]> GrantsAsync(MemberId member)
        => [.. (await _harness.Identity.Roles.LoadMemberPermissionInputsAsync(_owner.OrganizationId, member).ConfigureAwait(false))
            .Assignments.Select(static a => a.Role.Slug)];

    private Task<long> AuditCountAsync(RequestContext actor, AuditAction action)
        => _harness.AdminScalarAsync<long>(
            "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND actor_member_id = $2 AND action = $3;",
            actor.OrganizationId.Value,
            actor.MemberId.Value,
            (short)action);

    /// <summary>Runs a rival after the service under test has read the catalog.</summary>
    private sealed class RivalRoleStore(IOrganizationRoleStore inner) : IOrganizationRoleStore
    {
        private Func<Task>? _rival;
        private bool _once;

        public int Reads { get; private set; }

        public void Once(Func<Task> rival) => (_rival, _once) = (rival, true);

        public void EveryTime(Func<Task> rival) => (_rival, _once) = (rival, false);

        public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(OrganizationId organizationId, CancellationToken ct = default)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await inner.ListOrganizationRolesAsync(organizationId, ct).ConfigureAwait(false);
            this.Reads++;
            if (_rival is { } rival)
            {
                _rival = _once ? null : rival;
                await rival().ConfigureAwait(false);
            }

            return roles;
        }

        public Task EnsureSystemRolesSeededAsync(OrganizationId organizationId, IReadOnlyList<OrganizationRoleDefinition> systemRoles, CancellationToken ct = default)
            => inner.EnsureSystemRolesSeededAsync(organizationId, systemRoles, ct);

        public Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(OrganizationId organizationId, IReadOnlyList<RoleId> roleIds, DateTimeOffset nowUtc, CancellationToken ct = default)
            => inner.ListMembersByRolesAsync(organizationId, roleIds, nowUtc, ct);

        public Task<RoleUpsertOutcome> UpsertOrganizationRoleAsync(OrganizationId organizationId, OrganizationRoleDefinition role, AuditLogEntry auditEntry, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
            => inner.UpsertOrganizationRoleAsync(organizationId, role, auditEntry, decidedOn, ct);

        public Task<RoleDeleteOutcome> DeleteCustomOrganizationRoleAsync(OrganizationId organizationId, RoleId roleId, string slug, long revision, DateTimeOffset nowUtc, AuditLogEntry auditEntry, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
            => inner.DeleteCustomOrganizationRoleAsync(organizationId, roleId, slug, revision, nowUtc, auditEntry, decidedOn, ct);

        public Task<SetMemberRolesOutcome> SetMemberRolesAsync(OrganizationId organizationId, MemberId targetMemberId, IReadOnlyList<MemberRoleAssignment> roleAssignments, bool keepsPermanentOwnerRole, DateTimeOffset nowUtc, AuditLogEntry auditEntry, IReadOnlyList<MemberRoleGrant>? basedOn, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
            => inner.SetMemberRolesAsync(organizationId, targetMemberId, roleAssignments, keepsPermanentOwnerRole, nowUtc, auditEntry, basedOn, decidedOn, ct);

        public Task<MemberPermissionInputs> LoadMemberPermissionInputsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => inner.LoadMemberPermissionInputsAsync(organizationId, memberId, ct);
    }
}
