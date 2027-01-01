// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

public sealed class StandaloneAuthAndRbacTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Pbkdf2Encoded_HashVerifyAndTamperDetection()
    {
        TestPbkdf2Config.EnsureFastIterations();
        string hash = Pbkdf2.Encoded.Hash("Correct-Horse-Battery-99!");

        Assert.True(Pbkdf2.Encoded.Verify("Correct-Horse-Battery-99!", hash));
        Assert.False(Pbkdf2.Encoded.Verify("wrong-password", hash));
        string suffix = hash.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA";
        Assert.False(Pbkdf2.Encoded.Verify("Correct-Horse-Battery-99!", hash[..^2] + suffix));
        Assert.False(Pbkdf2.Encoded.Verify("Correct-Horse-Battery-99!", "not-a-valid-hash"));
    }

    [Fact]
    public async Task ServerBootstrapService_CreatesOrganizationRolesAndOwnerIdempotently()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        ServerBootstrapService bootstrap = new(store, store, store, store, time);

        BootstrapOrganizationCommand cmd = new()
        {
            OrganizationSlug = "acme",
            OrganizationName = "Acme Corp",
            OwnerEmail = "owner@acme.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        };

        (OrganizationId organizationId1, MemberId ownerId1) = await bootstrap.BootstrapAsync(cmd).ConfigureAwait(true);
        (OrganizationId organizationId2, MemberId ownerId2) = await bootstrap.BootstrapAsync(cmd).ConfigureAwait(true);

        Assert.Equal(organizationId1, organizationId2);
        Assert.Equal(ownerId1, ownerId2);

        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organizationId1).ConfigureAwait(true);
        Assert.Equal(8, roles.Count);

        IReadOnlyList<MemberAssignedRole> ownerRoles = (await store.LoadMemberPermissionInputsAsync(organizationId1, ownerId1).ConfigureAwait(true)).Assignments;
        _ = Assert.Single(ownerRoles);
        Assert.Equal(SystemRoleCatalog.OwnerSlug, ownerRoles[0].Role.Slug);
    }

    [Fact]
    public async Task PasswordSignIn_PreProvisionedFlowAndChangeOwnPassword()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        RecordingRealtimePublisher realtime = new();
        MemberPermissionResolver permissionResolver = new(store, store, store, realtime, time);
        MemberAccountService accounts = new(store, store, store, store, realtime, time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), store);
        IdentitySessionService identity = new(
            store,
            store,
            store,
            new ConnectionAuthThrottle(),
            permissionResolver,
            realtime,
            time,
            NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), store);

        ServerBootstrapService bootstrap = new(store, store, store, store, time);
        (OrganizationId organizationId, MemberId ownerId) = await bootstrap.BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "acme",
            OrganizationName = "Acme",
            OwnerEmail = "owner@acme.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(true);

        // Unknown organization or email fails with the same InvalidCredentials as a wrong password.
        SignInWithPasswordOutcome unknownOrganization = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1UL,
            OrganizationSlug = "missing",
            Email = "owner@acme.vn",
            Password = "Owner-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.False(unknownOrganization.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, unknownOrganization.Failure);

        SignInWithPasswordOutcome unknownEmail = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1UL,
            OrganizationSlug = "acme",
            Email = "nobody@acme.vn",
            Password = "Owner-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.False(unknownEmail.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, unknownEmail.Failure);

        // Owner signs in with valid password.
        SignInWithPasswordOutcome ownerSignIn = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 2UL,
            OrganizationSlug = "acme",
            Email = "owner@acme.vn",
            Password = "Owner-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.True(ownerSignIn.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(ownerSignIn.SessionToken));

        // Owner provisions a member with temporary password.
        RequestContext ownerCtx = new(
            organizationId,
            ownerId,
            ownerSignIn.DeviceSessionId,
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            ownerSignIn.Permissions,
            1,
            2UL,
            CancellationToken.None);

        ProvisionMemberOutcome provisioned = await accounts.ProvisionMemberAsync(ownerCtx, new ProvisionMemberCommand
        {
            Email = "staff@acme.vn",
            DisplayName = "Staff",
            InitialPassword = "Temp-Password-123!",
            MustChangePassword = true,
            RoleSlugs = [SystemRoleCatalog.MemberSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, provisioned.Status);

        // Wrong password returns InvalidCredentials.
        SignInWithPasswordOutcome wrongPw = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 3UL,
            OrganizationSlug = "acme",
            Email = "staff@acme.vn",
            Password = "wrong!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.False(wrongPw.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, wrongPw.Failure);

        // Valid password activates Invited member and reports MustChangePassword.
        SignInWithPasswordOutcome staffSignIn = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 4UL,
            OrganizationSlug = "acme",
            Email = "staff@acme.vn",
            Password = "Temp-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.True(staffSignIn.Succeeded);
        Assert.True(staffSignIn.MustChangePassword);

        MemberRecord? staffRecord = await store.GetMemberAsync(organizationId, provisioned.MemberId).ConfigureAwait(true);
        Assert.NotNull(staffRecord);
        Assert.Equal(MemberStatus.Active, staffRecord.Status);

        // Staff changes own password.
        RequestContext staffCtx = new(
            organizationId,
            provisioned.MemberId,
            staffSignIn.DeviceSessionId,
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            staffSignIn.Permissions,
            1,
            4UL,
            CancellationToken.None);

        (OpStatus badCurrent, _) = await accounts.ChangeOwnPasswordAsync(staffCtx, new ChangeOwnPasswordCommand
        {
            CurrentPassword = "not-temp-password",
            NewPassword = "New-Password-456!",
        }).ConfigureAwait(true);
        Assert.NotEqual(OpStatus.Ok, badCurrent);

        // The temporary password is not a new password: nothing is written and the change is still required.
        (OpStatus reused, _) = await accounts.ChangeOwnPasswordAsync(staffCtx, new ChangeOwnPasswordCommand
        {
            CurrentPassword = "Temp-Password-123!",
            NewPassword = "Temp-Password-123!",
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, reused);
        Assert.True((await store.GetMemberAsync(organizationId, provisioned.MemberId).ConfigureAwait(true))!.MustChangePassword);

        (OpStatus changed, _) = await accounts.ChangeOwnPasswordAsync(staffCtx, new ChangeOwnPasswordCommand
        {
            CurrentPassword = "Temp-Password-123!",
            NewPassword = "New-Password-456!",
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, changed);

        // New password works and MustChangePassword is now false.
        SignInWithPasswordOutcome reSignIn = await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 5UL,
            OrganizationSlug = "acme",
            Email = "staff@acme.vn",
            Password = "New-Password-456!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);
        Assert.True(reSignIn.Succeeded);
        Assert.False(reSignIn.MustChangePassword);
    }

    [Fact]
    public void EffectivePermissionSet_WildcardNeverGrantsOversee_ExplicitAuditorDoes()
    {
        OrganizationId organizationId = OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, s_now);
        OrganizationRoleDefinition ownerRole = FindRole(systemRoles, SystemRoleCatalog.OwnerSlug);
        OrganizationRoleDefinition auditorRole = FindRole(systemRoles, SystemRoleCatalog.AuditorSlug);

        EffectivePermissionSet ownerPerms = EffectivePermissionSet.FromDefinitions([ownerRole]);
        Assert.True(ownerPerms.HasPermission(Permissions.ChatMessagePost));
        Assert.True(ownerPerms.HasPermission(Permissions.OrganizationRoleManage));
        Assert.False(ownerPerms.HasPermission(Permissions.ComplianceOverseeRead));

        EffectivePermissionSet ownerWithAuditor = EffectivePermissionSet.FromDefinitions([ownerRole, auditorRole]);
        Assert.True(ownerWithAuditor.HasPermission(Permissions.ComplianceOverseeRead));
    }

    [Fact]
    public async Task OrganizationRbacService_AntiEscalationCustomRolesAndLiveEpochPush()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        RecordingRealtimePublisher realtime = new();
        MemberPermissionResolver permissionResolver = new(store, store, store, realtime, time);
        OrganizationRbacService rbac = new(store, store, permissionResolver, realtime, time);
        ServerBootstrapService bootstrap = new(store, store, store, store, time);
        MemberAccountService accounts = new(store, store, store, store, realtime, time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), store);

        (OrganizationId organizationId, MemberId ownerId) = await bootstrap.BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "rbac-organization",
            OrganizationName = "RBAC Organization",
            OwnerEmail = "owner@rbac.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(true);
        EffectivePermissionSet ownerPerms = EffectivePermissionSet.FromDefinitions([FindRole(roles, SystemRoleCatalog.OwnerSlug)]);
        RequestContext ownerCtx = new(
            organizationId,
            ownerId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            ownerPerms,
            1,
            1UL,
            CancellationToken.None);

        // Provision an Admin and a Member.
        ProvisionMemberOutcome adminProvision = await accounts.ProvisionMemberAsync(ownerCtx, new ProvisionMemberCommand
        {
            Email = "admin@rbac.vn",
            DisplayName = "Admin",
            InitialPassword = "Admin-Password-123!",
            RoleSlugs = [SystemRoleCatalog.AdminSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, adminProvision.Status);

        ProvisionMemberOutcome memberProvision = await accounts.ProvisionMemberAsync(ownerCtx, new ProvisionMemberCommand
        {
            Email = "member@rbac.vn",
            DisplayName = "Member",
            InitialPassword = "Member-Password-123!",
            RoleSlugs = [SystemRoleCatalog.MemberSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, memberProvision.Status);

        EffectivePermissionSet adminPerms = EffectivePermissionSet.FromDefinitions([FindRole(roles, SystemRoleCatalog.AdminSlug)]);
        RequestContext adminCtx = new(
            organizationId,
            adminProvision.MemberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Admin,
            OrganizationCapabilities.None,
            adminPerms,
            1,
            2UL,
            CancellationToken.None);

        // Admin (priority 200) CANNOT create a role with priority >= 200.
        UpsertOrganizationRoleOutcome tooHighPriority = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "super-admin",
            DisplayName = "Super Admin",
            Priority = 200,
            Permissions = [Permissions.ChatMessagePost],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, tooHighPriority.Status);

        // Admin CANNOT grant a permission it does not hold (compliance.oversee.read).
        UpsertOrganizationRoleOutcome escalatedPerm = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "sneaky-auditor",
            DisplayName = "Sneaky",
            Priority = 100,
            Permissions = [Permissions.ComplianceOverseeRead],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, escalatedPerm.Status);

        // Admin CAN create a custom role strictly below priority 200 with subset permissions.
        UpsertOrganizationRoleOutcome customCreated = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "support-lead",
            DisplayName = "Support Lead",
            Priority = 160,
            Permissions = [Permissions.ChatMessagePost, Permissions.ChatMentionAll],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, customCreated.Status);

        // Admin CANNOT assign Owner role (priority 255 >= 200).
        OpStatus assignOwner = await rbac.SetMemberRolesAsync(
            adminCtx,
            memberProvision.MemberId,
            [SystemRoleCatalog.OwnerSlug]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, assignOwner);

        // Admin CAN assign custom support-lead role and realtime receives live permission update.
        OpStatus assignCustom = await rbac.SetMemberRolesAsync(
            adminCtx,
            memberProvision.MemberId,
            ["support-lead"]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, assignCustom);
        _ = Assert.Single(realtime.PermissionUpdates);
        Assert.Equal(memberProvision.MemberId, realtime.PermissionUpdates[0].MemberId);
        Assert.True(realtime.PermissionUpdates[0].Permissions.HasPermission(Permissions.ChatMentionAll));
    }

    [Fact]
    public void RoomAuthorizer_EnforcesModeratorsOnlyAndLargeChannelThreshold()
    {
        OrganizationId organizationId = OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, s_now);
        EffectivePermissionSet memberPerms = EffectivePermissionSet.FromDefinitions([FindRole(systemRoles, SystemRoleCatalog.MemberSlug)]);
        EffectivePermissionSet readOnlyPerms = EffectivePermissionSet.FromDefinitions([FindRole(systemRoles, SystemRoleCatalog.ReadOnlySlug)]);

        RoomId roomId = RoomId.NewVersion7();
        RoomRecord modOnlyRoom = new()
        {
            OrganizationId = organizationId,
            Id = roomId,
            Kind = RoomKind.PublicChannel,
            Name = "announcements",
            PostPolicy = RoomPostPolicy.ModeratorsOnly,
            CreatedBy = MemberId.NewVersion7(),
            CreatedAt = s_now,
        };

        RoomMemberRecord regularMembership = new()
        {
            OrganizationId = organizationId,
            RoomId = roomId,
            MemberId = MemberId.NewVersion7(),
            Role = RoomMemberRole.Member,
            JoinedAt = s_now,
        };

        RoomMemberRecord modMembership = regularMembership with { Role = RoomMemberRole.Moderator };

        Assert.False(RoomAuthorizer.CanPostMessage(memberPerms, modOnlyRoom, regularMembership));
        Assert.True(RoomAuthorizer.CanPostMessage(memberPerms, modOnlyRoom, modMembership));
        Assert.False(RoomAuthorizer.CanPostMessage(readOnlyPerms, modOnlyRoom, modMembership));
        Assert.False(RoomAuthorizer.CanMentionAll(memberPerms, regularMembership, memberCount: 500, largeChannelThreshold: 200));
        Assert.True(RoomAuthorizer.CanMentionAll(memberPerms, modMembership, memberCount: 500, largeChannelThreshold: 200));
    }

    [Fact]
    public async Task RbacUpgrades_PermissionSubset_InheritanceDag_LiveFanOut_AndTimeBoxedExpiry_WorkEndToEnd()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        RecordingRealtimePublisher realtime = new();
        MemberPermissionResolver permissionResolver = new(store, store, store, realtime, time);
        OrganizationRbacService rbac = new(store, store, permissionResolver, realtime, time);
        ServerBootstrapService bootstrap = new(store, store, store, store, time);
        MemberAccountService accounts = new(store, store, store, store, realtime, time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), store);

        (OrganizationId organizationId, MemberId ownerId) = await bootstrap.BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "nx-rbac-pro",
            OrganizationName = "Nx RBAC Pro",
            OwnerEmail = "owner@nxpro.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(true);
        RequestContext ownerCtx = new(
            organizationId,
            ownerId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([FindRole(roles, SystemRoleCatalog.OwnerSlug)]),
            1,
            1UL,
            CancellationToken.None);

        ProvisionMemberOutcome adminProv = await accounts.ProvisionMemberAsync(ownerCtx, new ProvisionMemberCommand
        {
            Email = "admin@nxpro.vn",
            DisplayName = "Admin",
            InitialPassword = "Admin-Password-123!",
            RoleSlugs = [SystemRoleCatalog.AdminSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, adminProv.Status);

        ProvisionMemberOutcome staffProv = await accounts.ProvisionMemberAsync(ownerCtx, new ProvisionMemberCommand
        {
            Email = "staff@nxpro.vn",
            DisplayName = "Staff",
            InitialPassword = "Staff-Password-123!",
            RoleSlugs = [SystemRoleCatalog.MemberSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, staffProv.Status);

        RequestContext adminCtx = new(
            organizationId,
            adminProv.MemberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Admin,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([FindRole(roles, SystemRoleCatalog.AdminSlug)]),
            1,
            2UL,
            CancellationToken.None);

        // #1 Permission-Subset Guard: Admin (Priority 200, no compliance.oversee.read) CANNOT assign Auditor (Priority 155) or inherit from it.
        OpStatus adminAssignAuditor = await rbac.SetMemberRolesAsync(
            adminCtx,
            staffProv.MemberId,
            [SystemRoleCatalog.AuditorSlug]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, adminAssignAuditor);

        ProvisionMemberOutcome adminProvAuditor = await accounts.ProvisionMemberAsync(adminCtx, new ProvisionMemberCommand
        {
            Email = "sneaky@nxpro.vn",
            DisplayName = "Sneaky",
            InitialPassword = "Sneaky-Password-123!",
            RoleSlugs = [SystemRoleCatalog.AuditorSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, adminProvAuditor.Status);

        UpsertOrganizationRoleOutcome inheritAuditor = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "sneaky-inherit",
            DisplayName = "Sneaky Inherit",
            Priority = 150,
            Permissions = [],
            Inherits = [SystemRoleCatalog.AuditorSlug],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, inheritAuditor.Status);

        // Owner CAN create a high-priority custom role (220), and Admin CANNOT overwrite it with a lower priority.
        UpsertOrganizationRoleOutcome ownerHighRole = await rbac.UpsertOrganizationRoleAsync(ownerCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "senior-ops",
            DisplayName = "Senior Ops",
            Priority = 220,
            Permissions = [Permissions.ChatMessagePost],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ownerHighRole.Status);

        UpsertOrganizationRoleOutcome adminDemoteHigh = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "senior-ops",
            DisplayName = "Demoted Ops",
            Priority = 120,
            Permissions = [Permissions.ChatMessagePost],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, adminDemoteHigh.Status);

        // #4 Role Inheritance DAG: omni-base -> lead-agent flattens permissions; cycles & missing parents rejected.
        UpsertOrganizationRoleOutcome baseCreated = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "omni-base",
            DisplayName = "Omni Base",
            Priority = 115,
            Permissions = [Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, baseCreated.Status);

        UpsertOrganizationRoleOutcome childCreated = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "lead-agent",
            DisplayName = "Lead Agent",
            Priority = 150,
            Permissions = [Permissions.OmnichannelConversationAssign],
            Inherits = ["omni-base"],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, childCreated.Status);

        UpsertOrganizationRoleOutcome missingParent = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "bad-role",
            DisplayName = "Bad",
            Priority = 120,
            Permissions = [],
            Inherits = ["does-not-exist"],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, missingParent.Status);

        UpsertOrganizationRoleOutcome cyclic = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "omni-base",
            DisplayName = "Omni Base Cyclic",
            BaseRevision = await rbac.RevisionOfAsync(adminCtx, "omni-base").ConfigureAwait(true),
            Priority = 115,
            Permissions = [Permissions.OmnichannelConversationRead],
            Inherits = ["lead-agent"],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, cyclic.Status);

        // Cannot delete parent role while child still inherits from it (Conflict).
        OpStatus deleteWithDependent = await rbac.DeleteCurrentRoleAsync(adminCtx, "omni-base").ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, deleteWithDependent);

        // Assign child role "lead-agent" to staff -> staff holds both omni-base & lead-agent permissions.
        realtime.PermissionUpdates.Clear();
        Assert.Equal(OpStatus.Ok, await rbac.SetMemberRolesAsync(adminCtx, staffProv.MemberId, ["lead-agent"]).ConfigureAwait(true));
        MemberRecord staffAfterAssign = (await store.GetMemberAsync(organizationId, staffProv.MemberId).ConfigureAwait(true))!;
        EffectivePermissionSet staffEffective = await permissionResolver.ResolveEffectivePermissionsAsync(staffAfterAssign).ConfigureAwait(true);
        Assert.True(staffEffective.HasPermission(Permissions.OmnichannelConversationHandle));
        Assert.True(staffEffective.HasPermission(Permissions.OmnichannelConversationAssign));

        // #3 Live Fan-out: Updating parent "omni-base" transitively pushes update to staff holding "lead-agent".
        realtime.PermissionUpdates.Clear();
        UpsertOrganizationRoleOutcome baseUpdated = await rbac.UpsertOrganizationRoleAsync(adminCtx, new UpsertOrganizationRoleCommand
        {
            Slug = "omni-base",
            DisplayName = "Omni Base+",
            BaseRevision = await rbac.RevisionOfAsync(adminCtx, "omni-base").ConfigureAwait(true),
            Priority = 115,
            Permissions = [Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelNoteWrite],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, baseUpdated.Status);
        _ = Assert.Single(realtime.PermissionUpdates);
        Assert.True(realtime.PermissionUpdates[0].Permissions.HasPermission(Permissions.OmnichannelNoteWrite));

        // #5 Time-Boxed Role Assignment: Past expiry rejected; future expiry active before deadline and Empty at exact deadline.
        OpStatus pastExpiry = await rbac.SetMemberRolesAsync(
            ownerCtx,
            staffProv.MemberId,
            [SystemRoleCatalog.AuditorSlug],
            [time.GetUtcNow().AddMinutes(-1)]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, pastExpiry);

        DateTimeOffset expiry = time.GetUtcNow().AddMinutes(30);
        Assert.Equal(
            OpStatus.Ok,
            await rbac.SetMemberRolesAsync(ownerCtx, staffProv.MemberId, [SystemRoleCatalog.AuditorSlug], [expiry]).ConfigureAwait(true));

        EffectivePermissionSet beforeExpiry = await permissionResolver.ResolveEffectivePermissionsAsync(staffAfterAssign).ConfigureAwait(true);
        Assert.True(beforeExpiry.HasPermission(Permissions.ComplianceOverseeRead));
        Assert.Null(await permissionResolver.RefreshPermissionsIfExpiredAsync(organizationId, staffProv.MemberId, beforeExpiry).ConfigureAwait(true));

        time.Advance(TimeSpan.FromMinutes(30));
        EffectivePermissionSet atExpiry = await permissionResolver.ResolveEffectivePermissionsAsync(staffAfterAssign).ConfigureAwait(true);
        Assert.False(atExpiry.HasPermission(Permissions.ComplianceOverseeRead));
        Assert.Empty(atExpiry.RoleSlugs);

        realtime.PermissionUpdates.Clear();
        EffectivePermissionSet? refreshedOnExpire = await permissionResolver
            .RefreshPermissionsIfExpiredAsync(organizationId, staffProv.MemberId, beforeExpiry)
            .ConfigureAwait(true);
        Assert.NotNull(refreshedOnExpire);
        Assert.Empty(refreshedOnExpire.RoleSlugs);
        _ = Assert.Single(realtime.PermissionUpdates);
        Assert.Empty(realtime.PermissionUpdates[0].Permissions.RoleSlugs);

        // #3 Live Fan-out on Delete: deleting a standalone custom role downgrades its holders to Empty.
        Assert.Equal(OpStatus.Ok, await rbac.SetMemberRolesAsync(adminCtx, staffProv.MemberId, ["lead-agent"]).ConfigureAwait(true));
        realtime.PermissionUpdates.Clear();
        Assert.Equal(OpStatus.Ok, await rbac.DeleteCurrentRoleAsync(adminCtx, "lead-agent").ConfigureAwait(true));
        _ = Assert.Single(realtime.PermissionUpdates);
        Assert.Empty(realtime.PermissionUpdates[0].Permissions.RoleSlugs);
    }

    private static OrganizationRoleDefinition FindRole(IReadOnlyList<OrganizationRoleDefinition> roles, string slug)
    {
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, slug, StringComparison.Ordinal))
            {
                return roles[i];
            }
        }

        throw new InvalidOperationException($"Missing role '{slug}'.");
    }

    private sealed class RecordingRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public List<(OrganizationId OrganizationId, MemberId MemberId, EffectivePermissionSet Permissions, int Epoch)> PermissionUpdates { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            EffectivePermissionSet permissions,
            int permissionEpoch,
            CancellationToken ct = default)
        {
            this.PermissionUpdates.Add((organizationId, memberId, permissions, permissionEpoch));
            return Task.CompletedTask;
        }
    }
}
