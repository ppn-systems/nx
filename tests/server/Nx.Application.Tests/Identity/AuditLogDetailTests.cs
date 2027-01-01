// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity;

public sealed class AuditLogDetailTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task UpsertOrganizationRole_WritesSlugPriorityAndPermissions()
    {
        (InMemoryIdentityStore store, OrganizationRbacService rbac, RequestContext owner) = await ArrangeAsync().ConfigureAwait(true);

        UpsertOrganizationRoleOutcome outcome = await rbac.UpsertOrganizationRoleAsync(owner, new UpsertOrganizationRoleCommand
        {
            Slug = "support-lead",
            DisplayName = "Support Lead",
            Priority = 160,
            Permissions = [Permissions.ChatMessagePost, Permissions.ChatMentionAll],
        }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, outcome.Status);

        AuditLogListItem newest = await NewestAsync(store, owner.OrganizationId, AuditAction.CustomRoleUpserted).ConfigureAwait(true);
        Assert.Equal(AuditTargetKind.Role, newest.Entry.TargetKind);
        Assert.Equal(outcome.RoleId.Value, newest.Entry.TargetId);
        Assert.NotNull(newest.Entry.DetailJson);

        using JsonDocument doc = JsonDocument.Parse(newest.Entry.DetailJson!);
        Assert.Equal("support-lead", doc.RootElement.GetProperty("slug").GetString());
        Assert.Equal(160, doc.RootElement.GetProperty("priority").GetInt32());
        Assert.Contains(
            doc.RootElement.GetProperty("permissions").EnumerateArray(),
            static e => e.GetString() == Permissions.ChatMentionAll);
    }

    [Fact]
    public async Task SetMemberRoles_WritesRoleSlugs()
    {
        (InMemoryIdentityStore store, OrganizationRbacService rbac, RequestContext owner) = await ArrangeAsync().ConfigureAwait(true);
        MemberId target = MemberId.NewVersion7();
        await store.CreateProvisionedMemberAsync(
            owner.OrganizationId,
            new MemberRecord
            {
                OrganizationId = owner.OrganizationId,
                Id = target,
                DisplayName = "Target",
                EmailNormalized = "target@detail.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [],
            AuditLogEntry.Create(owner.OrganizationId, owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: target))
            .ConfigureAwait(true);

        OpStatus status = await rbac.SetMemberRolesAsync(owner, target, [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);

        AuditLogListItem newest = await NewestAsync(store, owner.OrganizationId, AuditAction.MemberRolesUpdated).ConfigureAwait(true);
        Assert.Equal(AuditTargetKind.Member, newest.Entry.TargetKind);
        Assert.Equal(target.Value, newest.Entry.TargetId);

        using JsonDocument doc = JsonDocument.Parse(newest.Entry.DetailJson!);
        JsonElement roles = doc.RootElement.GetProperty("roles");
        Assert.Equal(1, roles.GetArrayLength());
        Assert.Equal(SystemRoleCatalog.MemberSlug, roles[0].GetString());
    }

    private static async Task<AuditLogListItem> NewestAsync(InMemoryIdentityStore store, OrganizationId organizationId, AuditAction action)
    {
        IReadOnlyList<AuditLogListItem> rows = await store
            .ListAuditEntriesAsync(organizationId, new AuditLogQuery { Actions = [action], Limit = 10 })
            .ConfigureAwait(true);
        Assert.NotEmpty(rows);
        return rows[0];
    }

    private static async Task<(InMemoryIdentityStore Store, OrganizationRbacService Rbac, RequestContext Owner)> ArrangeAsync()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        NoopRealtimeControl realtimeControl = new();
        OrganizationRbacService rbac = new(store, store, new MemberPermissionResolver(store, store, store, realtimeControl, time), realtimeControl, time);
        (OrganizationId organizationId, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(
            new BootstrapOrganizationCommand
            {
                OrganizationSlug = "detail-organization",
                OrganizationName = "Detail Organization",
                OwnerEmail = "owner@detail.vn",
                OwnerDisplayName = "Owner",
                OwnerPassword = "Owner-Password-123!",
            }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(true);
        OrganizationRoleDefinition? ownerRole = null;
        for (int i = 0; i < roles.Count; i++)
        {
            if (roles[i].Slug == SystemRoleCatalog.OwnerSlug)
            {
                ownerRole = roles[i];
            }
        }

        RequestContext ctx = new(
            organizationId,
            ownerId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([ownerRole!]),
            1,
            1UL,
            CancellationToken.None);
        return (store, rbac, ctx);
    }

    private sealed class NoopRealtimeControl : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
