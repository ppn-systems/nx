// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Application.Tests.Identity.Members;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat;

/// <summary>A disabled member whose connection still holds its rights is refused before any room or label is read or changed.</summary>
public sealed class InactiveCallerTests
{
    [Fact]
    public async Task LabelsRoomCreationAndOversee_RefuseADisabledCaller()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore identity = new();
        InMemoryChatStore chat = new(time, identity);
        ChatTestServices service = ChatTestServicesFactory.Create(chat, identity, new MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher(), time);
        OrganizationId organization = OrganizationId.NewVersion7();
        OrganizationRoleDefinition[] roles = [.. SystemRoleCatalog.CreateSystemRoles(organization, time.GetUtcNow())
            .Where(static role => role.Slug is SystemRoleCatalog.OwnerSlug or SystemRoleCatalog.AuditorSlug)];
        await identity.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, time.GetUtcNow())).ConfigureAwait(true);
        MemberId disabled = await SeedAsync(identity, organization, roles[0].Id, MemberStatus.Disabled, time).ConfigureAwait(true);
        MemberId peer = await SeedAsync(identity, organization, roles[0].Id, MemberStatus.Active, time).ConfigureAwait(true);
        RequestContext context = new(
            organization,
            disabled,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(roles),
            1,
            1UL,
            CancellationToken.None);
        LabelId label = new(Guid.CreateVersion7());
        RoomId room = RoomId.NewVersion7();

        Assert.Equal(OpStatus.Unauthorized, (await service.SyncLabelsAsync(context).ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Unauthorized,
            (await service.UpsertLabelAsync(context, new UpsertConversationLabelCommand { Name = "Khách quen" }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, await service.DeleteLabelAsync(context, label).ConfigureAwait(true));
        Assert.Equal(OpStatus.Unauthorized, await service.SetRoomLabelsAsync(context, room, [label]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.OpenDirectRoomAsync(context, peer).ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Forbidden,
            (await service.CreateChannelAsync(context, new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "thong-bao" }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.ListOverseeRoomsAsync(context, RoomId.Empty, 50).ConfigureAwait(true)).Status);
        Assert.Empty(chat.OverseeAuditSnapshot());
    }

    private static async Task<MemberId> SeedAsync(
        InMemoryIdentityStore identity,
        OrganizationId organization,
        RoleId role,
        MemberStatus status,
        TimeProvider time)
    {
        MemberId member = MemberId.NewVersion7();
        await identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Thành viên thử",
                EmailNormalized = $"{member.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = time.GetUtcNow(),
            },
            [new MemberRoleAssignment(role, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            }).ConfigureAwait(false);
        return member;
    }
}
