// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Tests.Identity.Members;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.StaffRecords;

/// <summary>Only a standing owner makes, changes or gives a role that carries a staff record node.</summary>
public sealed class StaffRoleGrantTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);
    private static readonly string[] s_nodes = [Permissions.StaffRecordRead, Permissions.StaffRecordManage, Permissions.StaffRecordReveal];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAdministrator_WithOrWithoutTheNodes_CannotMakeChangeOrGiveAStaffRole(bool holdsNodes)
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        RequestContext admin = holdsNodes ? await w.ContextAsync(SystemRoleCatalog.AdminSlug, "hr").ConfigureAwait(true)
            : await w.ContextAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        // Create with a node, create by inheriting one.
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "readers", [Permissions.StaffRecordRead]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "heirs", [Permissions.ChatMessagePost], "hr").ConfigureAwait(true));

        // As stored: take the node out of the role or of the parent it inherits, rename it, delete it.
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "hr", [Permissions.ChatMessagePost], "hr-base", existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "hr-base", [Permissions.ChatMessagePost], existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "hr-direct", [Permissions.ChatMessagePost], existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "hr-direct", s_nodes, existing: true, name: "Renamed").ConfigureAwait(true));
        Assert.Equal(
            OpStatus.Forbidden,
            await w.Rbac.DeleteOrganizationRoleAsync(admin, "hr-direct", await w.RevisionAsync("hr-direct").ConfigureAwait(true)).ConfigureAwait(true));

        // Assign, keep in the same request, provision.
        Assert.Equal(OpStatus.Forbidden, await w.Rbac.SetMemberRolesAsync(admin, w.Plain, ["hr"]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.Rbac.SetMemberRolesAsync(admin, w.Plain, [SystemRoleCatalog.MemberSlug, "hr"]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.ProvisionAsync(admin, "new@sr.vn", "hr").ConfigureAwait(true));

        // Everything else stays theirs.
        Assert.Equal(OpStatus.Ok, await w.SaveAsync(admin, "support", [Permissions.ChatMessagePost]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.ProvisionAsync(admin, "other@sr.vn", "support").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheOwner_MakesChangesAndGivesStaffRoles()
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        RequestContext owner = w.Owner;

        Assert.Equal(OpStatus.Ok, await w.SaveAsync(owner, "readers", [Permissions.StaffRecordRead]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.SaveAsync(owner, "heirs", [Permissions.ChatMessagePost], "hr").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.SaveAsync(owner, "hr-direct", [Permissions.ChatMessagePost], existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.Rbac.SetMemberRolesAsync(owner, w.Plain, ["hr"]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.ProvisionAsync(owner, "new@sr.vn", "hr").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnAdministratorWithoutTheNodes_CanNeitherStripTheRoleNorResetTheHoldersPassword()
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        RequestContext admin = await w.ContextAsync(SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "hr-base", [Permissions.ChatMessagePost], existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await w.Admin.ResetPasswordAsync(admin, w.HrMember, "Another-Passw0rd!x").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await w.Rbac.SetMemberRolesAsync(admin, w.HrMember, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true));
    }

    [Fact]
    public async Task TakingAStaffRoleFromAMember_NeedsOnlyAuthorityOverThatMember()
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        RequestContext admin = await w.ContextAsync(SystemRoleCatalog.AdminSlug, "hr").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await w.Rbac.SetMemberRolesAsync(admin, w.HrMember, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true));
    }

    [Fact]
    public async Task AStoredOwnerRoleFromBeforeTheNodes_GetsThemAtTheNextRoleList()
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        OrganizationRoleDefinition owner = (await w.Store.ListOrganizationRolesAsync(w.Organization).ConfigureAwait(true))
            .Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug);
        OrganizationRoleDefinition old = owner with { Permissions = [.. owner.Permissions.Except(s_nodes)] };
        _ = await w.Store.UpsertOrganizationRoleAsync(
            w.Organization,
            old,
            AuditLogEntry.Create(w.Organization, w.Owner.MemberId, Nx.Contracts.Identity.Audit.AuditAction.CustomRoleUpserted, s_now),
            null).ConfigureAwait(true);
        Assert.False(EffectivePermissionSet.FromDefinitions([old]).HasPermission(Permissions.StaffRecordRead));

        IReadOnlyList<OrganizationRoleDefinition> listed = await w.Rbac.ListRolesAsync(w.Owner).ConfigureAwait(true);

        Assert.True(EffectivePermissionSet.FromDefinitions([listed.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)])
            .HasPermission(Permissions.StaffRecordRead));
        Assert.DoesNotContain(listed, r => r.IsSystem && r.Slug != SystemRoleCatalog.OwnerSlug && r.Permissions.Intersect(s_nodes).Any());
    }

    // The file library rights are passed on like the staff record nodes: by a standing owner only.
    [Theory]
    [InlineData(Permissions.ComplianceFileRead)]
    [InlineData(Permissions.ComplianceFileDelete)]
    public async Task AnAdministrator_CannotPassOnAFileLibraryRight(string node)
    {
        World w = await World.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await w.SaveAsync(w.Owner, "files", [node]).ConfigureAwait(true));
        RequestContext admin = await w.ContextAsync(SystemRoleCatalog.AdminSlug, "files").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "more", [node]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.SaveAsync(admin, "files", [Permissions.ChatMessagePost], existing: true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.Rbac.SetMemberRolesAsync(admin, w.Plain, ["files"]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await w.ProvisionAsync(admin, "files@sr.vn", "files").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await w.Rbac.SetMemberRolesAsync(w.Owner, w.Plain, ["files"]).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(Permissions.ComplianceFileRead)]
    [InlineData(Permissions.ComplianceFileDelete)]
    public void AFileLibraryRight_IsHeldOnlyByTheRoleThatListsIt_AndByTheOwner(string node)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> system = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        OrganizationRoleDefinition Role(string slug, string[] permissions, params string[] inherits)
            => system.Single(static r => r.Slug == SystemRoleCatalog.AdminSlug) with
            {
                Id = RoleId.NewVersion7(),
                Slug = slug,
                IsSystem = false,
                Permissions = [.. permissions],
                Inherits = [.. inherits],
            };
        bool Holds(params OrganizationRoleDefinition[] roles) => EffectivePermissionSet.FromDefinitions(roles).HasPermission(node);

        Assert.True(Holds(Role("files", [node])));
        Assert.True(Holds(system.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)));
        Assert.All(system.Where(static r => r.Slug != SystemRoleCatalog.OwnerSlug), r => Assert.False(Holds(r)));
        Assert.False(Holds(Role("all", ["*", "compliance.*", "compliance.file.*"])));
        Assert.DoesNotContain(
            node,
            RoleHierarchyCompiler.CompileCatalog([Role("files", [node]), Role("heir", [Permissions.ChatMessagePost], "files")])["heir"]
                .ExactPermissions.ToArray());
    }

    private sealed class World
    {
        public required InMemoryIdentityStore Store { get; init; }

        public required OrganizationRbacService Rbac { get; init; }

        public required MemberAccountService Accounts { get; init; }

        public required MemberAdminService Admin { get; init; }

        public required OrganizationId Organization { get; init; }

        public required RequestContext Owner { get; init; }

        public MemberId Plain { get; private set; }

        public MemberId HrMember { get; private set; }

        public static async Task<World> CreateAsync()
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            CountingRoleStore roles = new(store);
            RoleChangeHarness.RecordingRealtime realtime = new();
            MemberPermissionResolver resolver = new(roles, roles, store, realtime, time);
            (OrganizationId organization, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time)
                .BootstrapAsync(new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "sr-organization",
                    OrganizationName = "Organization",
                    OwnerEmail = "owner@sr.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Secret-Passw0rd!x",
                })
                .ConfigureAwait(false);
            IReadOnlyList<OrganizationRoleDefinition> system = await store.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
            World w = new()
            {
                Store = store,
                Organization = organization,
                Owner = Context(organization, ownerId, EffectivePermissionSet.FromDefinitions([system.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)])),
                Rbac = new OrganizationRbacService(roles, store, resolver, realtime, time),
                Accounts = new MemberAccountService(store, store, store, store, new MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher(), time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), store),
                Admin = new MemberAdminService(store, store, store, resolver, realtime, time, new InMemoryPushDeviceRegistry(), new InMemoryDataSubjectStore(), store),
            };
            Assert.Equal(OpStatus.Ok, await w.SaveAsync(w.Owner, "hr-base", s_nodes).ConfigureAwait(false));
            Assert.Equal(OpStatus.Ok, await w.SaveAsync(w.Owner, "hr", [Permissions.ChatMessagePost], "hr-base").ConfigureAwait(false));
            Assert.Equal(OpStatus.Ok, await w.SaveAsync(w.Owner, "hr-direct", s_nodes).ConfigureAwait(false));
            Assert.Equal(OpStatus.Ok, await w.ProvisionAsync(w.Owner, "plain@sr.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(false));
            w.Plain = await w.IdOfAsync("plain@sr.vn").ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, await w.ProvisionAsync(w.Owner, "hr@sr.vn", "hr").ConfigureAwait(false));
            w.HrMember = await w.IdOfAsync("hr@sr.vn").ConfigureAwait(false);
            return w;
        }

        public async Task<RequestContext> ContextAsync(params string[] slugs)
        {
            IReadOnlyList<OrganizationRoleDefinition> all = await this.Store.ListOrganizationRolesAsync(this.Organization).ConfigureAwait(false);
            // An inherited node counts, as it does for a signed-in member.
            List<OrganizationRoleDefinition> held = [.. all.Where(r => slugs.Contains(r.Slug) || (r.Slug == "hr-base" && slugs.Contains("hr")))];
            MemberId id = MemberId.NewVersion7();
            Assert.Equal(OpStatus.Ok, await this.ProvisionAsync(this.Owner, $"{id.Value:N}@sr.vn", slugs).ConfigureAwait(false));
            return Context(this.Organization, await this.IdOfAsync($"{id.Value:N}@sr.vn").ConfigureAwait(false), EffectivePermissionSet.FromDefinitions(held));
        }

        public async Task<long> RevisionAsync(string slug)
            => (await this.Store.ListOrganizationRolesAsync(this.Organization).ConfigureAwait(false)).Single(r => r.Slug == slug).Revision;

        public async Task<OpStatus> SaveAsync(
            RequestContext context,
            string slug,
            string[] permissions,
            string? inherits = null,
            bool existing = false,
            string? name = null)
            => (await this.Rbac.UpsertOrganizationRoleAsync(context, new UpsertOrganizationRoleCommand
            {
                Slug = slug,
                DisplayName = name ?? slug,
                Priority = 50,
                Permissions = [.. permissions],
                Inherits = inherits is null ? [] : [inherits],
                BaseRevision = existing ? await this.RevisionAsync(slug).ConfigureAwait(false) : 0,
            }).ConfigureAwait(false)).Status;

        public async Task<OpStatus> ProvisionAsync(RequestContext context, string email, params string[] roles)
            => (await this.Accounts.ProvisionMemberAsync(context, new ProvisionMemberCommand
            {
                Email = email,
                DisplayName = "Member",
                InitialPassword = "Secret-Passw0rd!x",
                RoleSlugs = [.. roles],
            }).ConfigureAwait(false)).Status;

        private async Task<MemberId> IdOfAsync(string email)
            => (await this.Store.FindMemberByEmailAsync(this.Organization, email).ConfigureAwait(false))!.Id;

        private static RequestContext Context(OrganizationId organization, MemberId member, EffectivePermissionSet permissions)
            => new(organization, member, DeviceSessionId.NewVersion7(), Guid.NewGuid(), OrganizationRole.Member, OrganizationCapabilities.None, permissions, 1, 1UL, CancellationToken.None);
    }
}
