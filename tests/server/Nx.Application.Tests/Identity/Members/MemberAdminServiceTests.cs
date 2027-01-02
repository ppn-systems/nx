// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

public sealed class MemberAdminServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SetDisabled_Self_ReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpStatus status = await f.Service.SetDisabledAsync(f.Owner, f.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetDisabled_LastOwner_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId secondOwner = await f.AddMemberAsync("owner2@admin.vn", "Owner Two", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        RequestContext secondOwnerContext = await f.ContextForAsync(secondOwner, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, secondOwner, true).ConfigureAwait(true));

        // The first owner is now the only active owner; the (now disabled) second owner's stale context must not remove them.
        OpStatus status = await f.Service.SetDisabledAsync(secondOwnerContext, f.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        MemberRecord? stillActive = await f.Store.GetMemberAsync(f.Owner.OrganizationId, f.Owner.MemberId).ConfigureAwait(true);
        Assert.Equal(MemberStatus.Active, stillActive!.Status);
    }

    [Fact]
    public async Task SetDisabled_HigherPriorityTarget_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId admin = await f.AddMemberAsync("admin@admin.vn", "Admin", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext adminContext = await f.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        Assert.True(adminContext.Permissions.HasPermission(Permissions.OrganizationMemberDisable));

        OpStatus status = await f.Service.SetDisabledAsync(adminContext, f.Owner.MemberId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetDisabled_Member_RevokesSessionsAndWritesAudit()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@admin.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId session = await f.AddSessionAsync(target).ConfigureAwait(true);

        OpStatus status = await f.Service.SetDisabledAsync(f.Owner, target, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        MemberRecord? member = await f.Store.GetMemberAsync(f.Owner.OrganizationId, target).ConfigureAwait(true);
        Assert.Equal(MemberStatus.Disabled, member!.Status);
        DeviceSessionRecord? revoked = await f.Store.GetDeviceSessionAsync(f.Owner.OrganizationId, session).ConfigureAwait(true);
        _ = Assert.NotNull(revoked!.RevokedAt);
        Assert.Equal(SessionRevokeReason.AccountDisabled, revoked.RevokeReason);
        Assert.Contains((target, session, SessionRevokeReason.AccountDisabled), f.Realtime.Disconnected);

        AuditLogListItem audit = Assert.Single(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
        Assert.Equal(target.Value, audit.Entry.TargetMemberId?.Value);
        Assert.Equal(f.Owner.MemberId, audit.Entry.ActorMemberId);
    }

    [Fact]
    public async Task SetDisabled_AlreadyDisabled_WritesNoAudit()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("carol@admin.vn", "Carol", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, true).ConfigureAwait(true));

        _ = Assert.Single(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, false).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, false).ConfigureAwait(true));
        _ = Assert.Single(await f.AuditsAsync(AuditAction.MemberEnabled).ConfigureAwait(true));
        MemberRecord? member = await f.Store.GetMemberAsync(f.Owner.OrganizationId, target).ConfigureAwait(true);
        Assert.Equal(MemberStatus.Active, member!.Status);
    }

    [Fact]
    public async Task Update_DuplicateEmail_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("dave@admin.vn", "Dave", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await f.AddMemberAsync("erin@admin.vn", "Erin", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        OpStatus status = await f.Service.UpdateAsync(f.Owner, target, "Dave", "ERIN@admin.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task Update_ChangedName_AuditListsFieldNamesOnly()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("frank@admin.vn", "Frank", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        OpStatus status = await f.Service.UpdateAsync(f.Owner, target, "Franklin Secret", "frank@admin.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        AuditLogListItem audit = Assert.Single(await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true));
        using JsonDocument detail = JsonDocument.Parse(audit.Entry.DetailJson!);
        _ = Assert.Single(detail.RootElement.EnumerateObject());
        JsonElement fields = detail.RootElement.GetProperty("fields");
        Assert.Equal(1, fields.GetArrayLength());
        Assert.Equal("displayName", fields[0].GetString());
        Assert.DoesNotContain("Franklin", audit.Entry.DetailJson, StringComparison.Ordinal);

        // An identical second request changes nothing and writes no further audit row.
        Assert.Equal(OpStatus.Ok, await f.Service.UpdateAsync(f.Owner, target, "Franklin Secret", "frank@admin.vn").ConfigureAwait(true));
        _ = Assert.Single(await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task Update_AnEmptyField_LeavesTheStoredValue_AndTheAuditNamesTheOtherOnly()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("typo@admin.vn", "Frank", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.UpdateAsync(f.Owner, target, string.Empty, "right@admin.vn").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await f.Service.UpdateAsync(f.Owner, target, "Franklin", string.Empty).ConfigureAwait(true));

        MemberRecord stored = (await f.Store.GetMemberAsync(f.Owner.OrganizationId, target).ConfigureAwait(true))!;
        Assert.Equal(("Franklin", "right@admin.vn"), (stored.DisplayName, stored.EmailNormalized));
        IReadOnlyList<AuditLogListItem> audits = await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true);
        Assert.Equal(
            ["{\"fields\":[\"displayName\"]}", "{\"fields\":[\"email\"]}"],
            audits.Select(a => a.Entry.DetailJson!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Update_BothFieldsEmpty_IsInvalid()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("frank@admin.vn", "Frank", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await f.Service.UpdateAsync(f.Owner, target, string.Empty, string.Empty).ConfigureAwait(true));
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task ResetPassword_SetsMustChangeAndRevokesSessions()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("gina@admin.vn", "Gina", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DeviceSessionId session = await f.AddSessionAsync(target).ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.ResetPasswordAsync(f.Owner, target, "Brand-New-Password-9!").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        MemberRecord? member = await f.Store.GetMemberAsync(f.Owner.OrganizationId, target).ConfigureAwait(true);
        Assert.True(member!.MustChangePassword);
        Assert.True(Pbkdf2.Encoded.Verify("Brand-New-Password-9!", member.PasswordHash!));
        DeviceSessionRecord? revoked = await f.Store.GetDeviceSessionAsync(f.Owner.OrganizationId, session).ConfigureAwait(true);
        Assert.Equal(SessionRevokeReason.AdminRevoked, revoked!.RevokeReason);
        Assert.Contains((target, session, SessionRevokeReason.AdminRevoked), f.Realtime.Disconnected);

        AuditLogListItem audit = Assert.Single(await f.AuditsAsync(AuditAction.PasswordResetByAdmin).ConfigureAwait(true));
        Assert.Null(audit.Entry.DetailJson);

        Assert.Equal(new PasswordWriteOutcome(OpStatus.Invalid, 8), await f.Service.ResetPasswordAsync(f.Owner, target, "short").ConfigureAwait(true));
    }

    [Fact]
    public async Task ListDeviceSessions_OtherMemberWithoutPermission_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId alice = await f.AddMemberAsync("alice@admin.vn", "Alice", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId bob = await f.AddMemberAsync("bob2@admin.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await f.AddSessionAsync(bob).ConfigureAwait(true);
        RequestContext aliceContext = await f.ContextForAsync(alice, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<DeviceSessionRecord> sessions) = await f.Service
            .ListDeviceSessionsAsync(aliceContext, bob)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(sessions);

        (OpStatus ownStatus, _) = await f.Service.ListDeviceSessionsAsync(aliceContext, MemberId.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ownStatus);

        (OpStatus ownerStatus, IReadOnlyList<DeviceSessionRecord> bobSessions) = await f.Service
            .ListDeviceSessionsAsync(f.Owner, bob)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ownerStatus);
        _ = Assert.Single(bobSessions);
    }

    [Fact]
    public async Task ListMembers_RequiresMemberAdministrationPermission()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain@admin.vn", "Plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext plainContext = await f.ContextForAsync(plain, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        Assert.True(plainContext.Permissions.HasPermission(Permissions.OrganizationMemberRead));

        (OpStatus denied, IReadOnlyList<AdminMemberRow> none) = await f.Service.ListMembersAsync(plainContext).ConfigureAwait(true);
        (OpStatus allowed, IReadOnlyList<AdminMemberRow> rows) = await f.Service.ListMembersAsync(f.Owner).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, denied);
        Assert.Empty(none);
        Assert.Equal(OpStatus.Ok, allowed);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task ResetPassword_TargetHoldsPermissionCallerLacks_ReturnsForbidden_AndWritesNothing()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (RequestContext hr, MemberId auditor) = await SeedHrCallerAndAuditorAsync(f).ConfigureAwait(true);
        string hashBefore = (await f.Store.GetMemberAsync(f.Owner.OrganizationId, auditor).ConfigureAwait(true))!.PasswordHash!;
        DeviceSessionId session = await f.AddSessionAsync(auditor).ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.ResetPasswordAsync(hr, auditor, "Brand-New-Password-9!").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal(hashBefore, (await f.Store.GetMemberAsync(f.Owner.OrganizationId, auditor).ConfigureAwait(true))!.PasswordHash);
        Assert.Empty(await f.AuditsAsync(AuditAction.PasswordResetByAdmin).ConfigureAwait(true));
        Assert.Null((await f.Store.GetDeviceSessionAsync(f.Owner.OrganizationId, session).ConfigureAwait(true))!.RevokedAt);
        Assert.Empty(f.Realtime.Disconnected);
    }

    [Fact]
    public async Task SetDisabled_TargetHoldsPermissionCallerLacks_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (RequestContext hr, MemberId auditor) = await SeedHrCallerAndAuditorAsync(f).ConfigureAwait(true);

        OpStatus status = await f.Service.SetDisabledAsync(hr, auditor, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal(MemberStatus.Active, (await f.Store.GetMemberAsync(f.Owner.OrganizationId, auditor).ConfigureAwait(true))!.Status);
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberDisabled).ConfigureAwait(true));
    }

    [Fact]
    public async Task Update_TargetHoldsPermissionCallerLacks_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (RequestContext hr, MemberId auditor) = await SeedHrCallerAndAuditorAsync(f).ConfigureAwait(true);

        OpStatus status = await f.Service.UpdateAsync(hr, auditor, "Renamed", "auditor@admin.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal("Auditor", (await f.Store.GetMemberAsync(f.Owner.OrganizationId, auditor).ConfigureAwait(true))!.DisplayName);
        Assert.Empty(await f.AuditsAsync(AuditAction.MemberUpdatedByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task ResetPassword_TargetWithOnlyPermissionsCallerHolds_StillSucceeds()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (RequestContext hr, _) = await SeedHrCallerAndAuditorAsync(f).ConfigureAwait(true);
        // The built-in member role has equal priority and extra permissions, so the control uses a lower-priority role
        // whose permissions are a subset of the caller's.
        await UpsertRoleAsync(f, "helpdesk", 10, [Permissions.OrganizationMemberRead]).ConfigureAwait(true);
        MemberId helpdesk = await f.AddMemberAsync("helpdesk@admin.vn", "Helpdesk", "helpdesk").ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.ResetPasswordAsync(hr, helpdesk, "Brand-New-Password-9!").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(await f.AuditsAsync(AuditAction.PasswordResetByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task ResetPassword_OwnerCallerOnAuditorTarget_StillSucceeds()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (_, MemberId auditor) = await SeedHrCallerAndAuditorAsync(f).ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.ResetPasswordAsync(f.Owner, auditor, "Brand-New-Password-9!").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(await f.AuditsAsync(AuditAction.PasswordResetByAdmin).ConfigureAwait(true));
    }

    [Fact]
    public async Task EveryGatedOperation_RefusesACallerWithoutTheRight_AndOneWithoutAnIdentity()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("gated@admin.vn", "Gated", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext powerless = f.Owner with { Permissions = EffectivePermissionSet.Empty };
        RequestContext nobody = f.Owner with { MemberId = MemberId.Empty };

        foreach ((RequestContext caller, OpStatus expected) in new[] { (powerless, OpStatus.Forbidden), (nobody, OpStatus.Unauthorized) })
        {
            Assert.Equal(expected, (await f.Service.ListMembersAsync(caller).ConfigureAwait(true)).Status);
            Assert.Equal(expected, await f.Service.SetDisabledAsync(caller, target, true).ConfigureAwait(true));
            Assert.Equal(expected, await f.Service.UpdateAsync(caller, target, "Other", "other@admin.vn").ConfigureAwait(true));
            Assert.Equal(expected, (await f.Service.ResetPasswordAsync(caller, target, "Brand-New-Password-9!").ConfigureAwait(true)).Status);
            Assert.Equal(expected, (await f.Service.ListDeviceSessionsAsync(caller, target).ConfigureAwait(true)).Status);
            Assert.Equal(expected, (await f.Service.ListDeviceSessionsAsync(caller, MemberId.Empty).ConfigureAwait(true)).Status);
        }
    }

    private static async Task UpsertRoleAsync(Fixture f, string slug, short priority, string[] permissions)
    {
        _ = await f.Store.UpsertOrganizationRoleAsync(
            f.Owner.OrganizationId,
            new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = f.Owner.OrganizationId,
                Slug = slug,
                DisplayName = slug,
                Priority = priority,
                AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                Permissions = permissions,
                CreatedAt = s_now,
            },
            AuditLogEntry.Create(f.Owner.OrganizationId, f.Owner.MemberId, AuditAction.CustomRoleUpserted, s_now), null).ConfigureAwait(false);
    }

    private static async Task<(RequestContext Caller, MemberId Auditor)> SeedHrCallerAndAuditorAsync(Fixture f)
    {
        await UpsertRoleAsync(
            f,
            "hr-admin",
            100,
            [Permissions.OrganizationMemberRead, Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable]).ConfigureAwait(false);
        await UpsertRoleAsync(f, "auditor", 10, [Permissions.ComplianceOverseeRead]).ConfigureAwait(false);
        MemberId hr = await f.AddMemberAsync("hr@admin.vn", "HR", "hr-admin").ConfigureAwait(false);
        MemberId auditor = await f.AddMemberAsync("auditor@admin.vn", "Auditor", "auditor").ConfigureAwait(false);
        RequestContext caller = await f.ContextForAsync(hr, "hr-admin").ConfigureAwait(false);
        return (caller, auditor);
    }

    [Fact]
    public async Task SetDisabled_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall()
    {
        (Fixture f, CountingPushRegistry push, MemberId target, DeviceSessionId[] sessions, Guid[] ids, Guid otherId) =
            await SeedPushScenarioAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, true).ConfigureAwait(true));

        AssertOneMemberWideCall(f, push, target, sessions, ids, otherId, SessionRevokeReason.AccountDisabled);
    }

    [Fact]
    public async Task ResetMemberPassword_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall()
    {
        (Fixture f, CountingPushRegistry push, MemberId target, DeviceSessionId[] sessions, Guid[] ids, Guid otherId) =
            await SeedPushScenarioAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.ResetPasswordAsync(f.Owner, target, "Brand-New-Password-9!").ConfigureAwait(true));

        AssertOneMemberWideCall(f, push, target, sessions, ids, otherId, SessionRevokeReason.AdminRevoked);
    }

    [Fact]
    public async Task SetDisabled_MemberWithoutSessions_MakesNoPushInvalidationCall()
    {
        CountingPushRegistry push = new(new InMemoryPushDeviceRegistry());
        Fixture f = await Fixture.CreateAsync(push).ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("nosess@admin.vn", "No Sessions", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.SetDisabledAsync(f.Owner, target, true).ConfigureAwait(true));

        Assert.Equal(0, push.ForMemberCalls);
        Assert.Equal(0, push.ForSessionCalls);
    }

    [Fact]
    public async Task SetDisabled_ForbiddenTarget_MakesNoPushInvalidationCall()
    {
        CountingPushRegistry push = new(new InMemoryPushDeviceRegistry());
        Fixture f = await Fixture.CreateAsync(push).ConfigureAwait(true);
        MemberId admin = await f.AddMemberAsync("admin2@admin.vn", "Admin", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext adminContext = await f.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await f.Service.SetDisabledAsync(adminContext, f.Owner.MemberId, true).ConfigureAwait(true));

        Assert.Equal(0, push.ForMemberCalls);
        Assert.Equal(0, push.ForSessionCalls);
    }

    private static async Task<(Fixture F, CountingPushRegistry Push, MemberId Target, DeviceSessionId[] Sessions, Guid[] Ids, Guid OtherId)> SeedPushScenarioAsync()
    {
        InMemoryPushDeviceRegistry inner = new();
        CountingPushRegistry push = new(inner);
        Fixture f = await Fixture.CreateAsync(push).ConfigureAwait(false);
        MemberId target = await f.AddMemberAsync("push@admin.vn", "Push Target", SystemRoleCatalog.MemberSlug).ConfigureAwait(false);
        MemberId other = await f.AddMemberAsync("pushother@admin.vn", "Push Other", SystemRoleCatalog.MemberSlug).ConfigureAwait(false);
        DeviceSessionId[] sessions =
        [
            await f.AddSessionAsync(target).ConfigureAwait(false),
            await f.AddSessionAsync(target).ConfigureAwait(false),
            await f.AddSessionAsync(target).ConfigureAwait(false),
        ];
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        Guid[] sessionRefs = [sessions[0].Value, sessions[1].Value, Guid.Empty];
        for (int i = 0; i < ids.Length; i++)
        {
            _ = await inner.UpsertDeviceAsync(NewDevice(f.Owner.OrganizationId, target, ids[i], i == 2 ? null : sessionRefs[i], "target-token-" + i)).ConfigureAwait(false);
        }

        Guid otherId = Guid.NewGuid();
        _ = await inner.UpsertDeviceAsync(NewDevice(f.Owner.OrganizationId, other, otherId, null, "other-token")).ConfigureAwait(false);
        return (f, push, target, sessions, ids, otherId);
    }

    private static PushDeviceRecord NewDevice(OrganizationId organizationId, MemberId memberId, Guid id, Guid? sessionId, string token)
        => new()
        {
            OrganizationId = organizationId,
            Id = id,
            MemberId = memberId,
            DeviceSessionId = sessionId,
            Provider = PushProvider.Fcm,
            Platform = PushPlatform.Android,
            Token = token,
        };

    private static void AssertOneMemberWideCall(
        Fixture f,
        CountingPushRegistry push,
        MemberId target,
        DeviceSessionId[] sessions,
        Guid[] ids,
        Guid otherId,
        SessionRevokeReason reason)
    {
        Assert.Equal(1, push.ForMemberCalls);
        Assert.Equal(0, push.ForSessionCalls);
        Assert.Equal(3, f.Realtime.Disconnected.Count);
        for (int i = 0; i < sessions.Length; i++)
        {
            Assert.Contains((target, sessions[i], reason), f.Realtime.Disconnected);
        }

        IReadOnlyList<PushDeviceRecord> rows = push.Inner.Rows;
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.False(push.Inner.IsActive(FindRow(rows, ids[i]).Id));
        }

        Assert.True(push.Inner.IsActive(FindRow(rows, otherId).Id));
    }

    private static PushDeviceRecord FindRow(IReadOnlyList<PushDeviceRecord> rows, Guid id)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Id == id)
            {
                return rows[i];
            }
        }

        throw new InvalidOperationException("Push device row not found.");
    }

    private sealed class CountingPushRegistry : IPushDeviceRegistry
    {
        public CountingPushRegistry(InMemoryPushDeviceRegistry inner) => this.Inner = inner;

        public InMemoryPushDeviceRegistry Inner { get; }

        public int ForSessionCalls { get; private set; }

        public int ForSessionsCalls { get; private set; }

        public int ForMemberCalls { get; private set; }

        public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
            => this.Inner.UpsertDeviceAsync(device, ct);

        public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        {
            this.ForSessionCalls++;
            return this.Inner.InvalidateDevicesForSessionAsync(organizationId, deviceSessionId, ct);
        }

        public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
        {
            this.ForSessionsCalls++;
            return this.Inner.InvalidateDevicesForSessionsAsync(organizationId, deviceSessionIds, ct);
        }

        public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            this.ForMemberCalls++;
            return this.Inner.InvalidateDevicesForMemberAsync(organizationId, memberId, ct);
        }

        public Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
            => this.Inner.InvalidateOwnedDeviceAsync(organizationId, memberId, deviceId, ct);

        public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
            => this.Inner.TrimActiveDevicesAsync(organizationId, memberId, maxActive, ct);
    }

    private sealed class Fixture
    {
        private Fixture(InMemoryIdentityStore store, MemberAdminService service, RecordingRealtimeControl realtime, RequestContext owner)
        {
            this.Store = store;
            this.Service = service;
            this.Realtime = realtime;
            this.Owner = owner;
        }

        public InMemoryIdentityStore Store { get; }

        public MemberAdminService Service { get; }

        public RecordingRealtimeControl Realtime { get; }

        public RequestContext Owner { get; }

        public static async Task<Fixture> CreateAsync(IPushDeviceRegistry? pushDevices = null)
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            RecordingRealtimeControl realtime = new();
            (OrganizationId organizationId, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "admin-organization",
                    OrganizationName = "Admin Organization",
                    OwnerEmail = "owner@admin.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                }).ConfigureAwait(false);

            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            MemberAdminService service = new(store, store, store, resolver, realtime, time, pushDevices ?? new InMemoryPushDeviceRegistry(), new InMemoryDataSubjectStore(), store);
            Fixture fixture = new(store, service, realtime, default);
            RequestContext owner = await fixture.ContextForAsync(organizationId, ownerId, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
            return new Fixture(store, service, realtime, owner);
        }

        public Task<RequestContext> ContextForAsync(MemberId memberId, string roleSlug)
            => this.ContextForAsync(this.Owner.OrganizationId, memberId, roleSlug);

        public async Task<RequestContext> ContextForAsync(OrganizationId organizationId, MemberId memberId, string roleSlug)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            OrganizationRoleDefinition? role = null;
            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i].Slug == roleSlug)
                {
                    role = roles[i];
                }
            }

            Assert.NotNull(role);
            return new RequestContext(
                organizationId,
                memberId,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([role]),
                1,
                1UL,
                CancellationToken.None);
        }

        public async Task<MemberId> AddMemberAsync(string email, string name, string roleSlug)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            RoleId roleId = default;
            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i].Slug == roleSlug)
                {
                    roleId = roles[i].Id;
                }
            }

            MemberId id = MemberId.NewVersion7();
            await this.Store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = id,
                    DisplayName = name,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = Pbkdf2.Encoded.Hash("Temp-Password-123!"),
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(roleId, null)],
                AuditLogEntry.Create(organizationId, this.Owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: id))
                .ConfigureAwait(false);
            return id;
        }

        public async Task<DeviceSessionId> AddSessionAsync(MemberId memberId)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            DeviceSessionId sessionId = DeviceSessionId.NewVersion7();
            _ = await this.Store.CompletePasswordSignInAsync(
                organizationId,
                (await this.Store.GetMemberAsync(organizationId, memberId).ConfigureAwait(false))!,
                new DeviceSessionRecord
                {
                    OrganizationId = organizationId,
                    Id = sessionId,
                    MemberId = memberId,
                    DeviceId = Guid.NewGuid(),
                    DeviceName = "Test device",
                    TokenHash = RandomNumberGenerator.GetBytes(32),
                    CreatedAt = s_now,
                    LastSeenAt = s_now,
                    IdleExpiresAt = s_now.AddDays(30),
                    AbsoluteExpiresAt = s_now.AddDays(90),
                },
                AuditLogEntry.Create(organizationId, memberId, AuditAction.PasswordSignInSucceeded, s_now, targetMemberId: memberId), [], static _ => throw new InvalidOperationException("No device limit is set."))
                .ConfigureAwait(false);
            return sessionId;
        }

        public Task<IReadOnlyList<AuditLogListItem>> AuditsAsync(AuditAction action)
            => this.Store.ListAuditEntriesAsync(this.Owner.OrganizationId, new AuditLogQuery { Actions = [action], Limit = 50 });
    }

    private sealed class RecordingRealtimeControl : ISessionRealtimeControl
    {
        public List<(MemberId Member, DeviceSessionId Session, SessionRevokeReason Reason)> Disconnected { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.Disconnected.Add((memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
