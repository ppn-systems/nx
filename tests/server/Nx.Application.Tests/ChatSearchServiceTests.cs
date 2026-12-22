// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using NSubstitute;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// DB-free service evidence for chat search: scope routing (one room versus every member room), tenant and membership
/// isolation, NFC normalization of the query, prefix matching and keyset paging through the in-memory double.
/// </summary>
public sealed class ChatSearchServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();

    public ChatSearchServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatRoomServiceComposer.Create(_chat, _identity, Substitute.For<IRealtimePublisher>(), _time);
    }

    [Fact]
    public async Task Search_OrganizationBMember_CannotFindOrganizationAMessages_InRoomAndAllRooms()
    {
        (RoomId roomA, List<MemberId> membersA) = await this.SeedRoomAsync(_organizationA, RoomKind.PublicChannel, 2, ["Báo cáo quý"]).ConfigureAwait(true);
        (RoomId _, List<MemberId> membersB) = await this.SeedRoomAsync(_organizationB, RoomKind.PublicChannel, 2, []).ConfigureAwait(true);
        RequestContext organizationB = this.Context(_organizationB, membersB[1]);

        (OpStatus inRoomStatus, IReadOnlyList<MessageRecord> inRoom) = await _service.SearchRoomMessagesAsync(organizationB, roomA, "bao cao", null, null, null, 50).ConfigureAwait(true);
        (OpStatus allStatus, IReadOnlyList<MessageRecord> all) = await _service.SearchRoomMessagesAsync(organizationB, RoomId.Empty, "bao cao", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, inRoomStatus);
        Assert.Empty(inRoom);
        Assert.Equal(OpStatus.Ok, allStatus);
        Assert.Empty(all);
        (OpStatus ownStatus, IReadOnlyList<MessageRecord> own) = await _service.SearchRoomMessagesAsync(this.Context(_organizationA, membersA[1]), RoomId.Empty, "bao cao", null, null, null, 50).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ownStatus);
        _ = Assert.Single(own);
    }

    [Fact]
    public async Task Search_NonMember_OfPrivateRoom_GetsNoRowsAndNotFoundStatus()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(_organizationA, RoomKind.PrivateChannel, 2, ["kế hoạch bí mật"]).ConfigureAwait(true);
        MemberId outsider = this.SeedMember(_organizationA);

        (OpStatus status, IReadOnlyList<MessageRecord> rows) = await _service.SearchRoomMessagesAsync(this.Context(_organizationA, outsider), room, "ke hoach", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(rows);
        Assert.NotEmpty(members);
    }

    [Fact]
    public async Task SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember()
    {
        (RoomId shared, List<MemberId> sharedMembers) = await this.SeedRoomAsync(_organizationA, RoomKind.PrivateChannel, 2, ["kế hoạch chung"]).ConfigureAwait(true);
        (RoomId secret, List<MemberId> _) = await this.SeedRoomAsync(_organizationA, RoomKind.PrivateChannel, 2, ["kế hoạch bí mật"]).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<MessageRecord> rows) = await _service.SearchRoomMessagesAsync(this.Context(_organizationA, sharedMembers[1]), RoomId.Empty, "ke hoach", null, null, null, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([shared], [.. rows.Select(static m => m.RoomId)]);
        Assert.DoesNotContain(rows, m => m.RoomId == secret);
    }

    [Fact]
    public async Task Search_NfdInput_MatchesNfcBody()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(_organizationA, RoomKind.PublicChannel, 2, ["Nguyễn Văn Đạt".Normalize(NormalizationForm.FormC)]).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<MessageRecord> rows) = await _service
            .SearchRoomMessagesAsync(this.Context(_organizationA, members[1]), room, "Nguye\u0302\u0303n", null, null, null, 50)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(rows);
    }

    [Fact]
    public async Task Search_Prefix_FindsPartialWord_AndFoldsAccents()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(_organizationA, RoomKind.PublicChannel, 2, ["Nguyễn Văn Đạt", "Xin chào"]).ConfigureAwait(true);
        RequestContext context = this.Context(_organizationA, members[1]);

        _ = Assert.Single((await _service.SearchRoomMessagesAsync(context, room, "nguy", null, null, null, 50).ConfigureAwait(true)).Messages);
        _ = Assert.Single((await _service.SearchRoomMessagesAsync(context, room, "đạt", null, null, null, 50).ConfigureAwait(true)).Messages);
        Assert.Empty((await _service.SearchRoomMessagesAsync(context, room, "!!!", null, null, null, 50).ConfigureAwait(true)).Messages);
        Assert.Empty((await _service.SearchRoomMessagesAsync(context, RoomId.Empty, string.Empty, null, null, null, 50).ConfigureAwait(true)).Messages);
    }

    [Fact]
    public async Task Search_KeysetCursor_PagesNewestFirstWithoutDuplicates()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(_organizationA, RoomKind.PublicChannel, 2, []).ConfigureAwait(true);
        for (int i = 0; i < 7; i++)
        {
            _ = await this.AppendAsync(_organizationA, room, members[0], $"report {i}").ConfigureAwait(true);
            if (i % 3 != 0)
            {
                _time.Advance(TimeSpan.FromMilliseconds(5));
            }
        }

        RequestContext context = this.Context(_organizationA, members[1]);
        foreach (RoomId scope in new[] { room, RoomId.Empty })
        {
            List<MessageRecord> collected = [];
            SearchCursor? cursor = null;
            for (int guard = 0; guard < 10; guard++)
            {
                (OpStatus status, IReadOnlyList<MessageRecord> page) = await _service.SearchRoomMessagesAsync(context, scope, "report", null, null, null, 3, cursor).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, status);
                if (page.Count == 0)
                {
                    break;
                }

                collected.AddRange(page);
                cursor = new SearchCursor(page[^1].CreatedAt, page[^1].Id);
            }

            Assert.Equal(7, collected.Count);
            Assert.Equal(7, collected.Select(static m => m.Id).Distinct().Count());
        }
    }

    [Fact]
    public async Task Search_QueryOver200Chars_IsInvalid_ForAllRoomsToo()
    {
        (RoomId _, List<MemberId> members) = await this.SeedRoomAsync(_organizationA, RoomKind.PublicChannel, 2, ["x"]).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<MessageRecord> rows) = await _service
            .SearchRoomMessagesAsync(this.Context(_organizationA, members[1]), RoomId.Empty, new string('a', 201), null, null, null, 50)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(rows);
    }

    private async Task<(RoomId Room, List<MemberId> Members)> SeedRoomAsync(OrganizationId organization, RoomKind kind, int memberCount, string[] bodies)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        List<MemberId> members = [];
        List<RoomMemberRecord> records = [];
        for (int i = 0; i < memberCount; i++)
        {
            MemberId id = this.SeedMember(organization);
            members.Add(id);
            records.Add(new RoomMemberRecord
            {
                OrganizationId = organization,
                RoomId = room,
                MemberId = id,
                Role = i == 0 ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = now,
            });
        }

        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = members[0],
                CreatedAt = now,
                MemberCount = memberCount,
            },
            [.. records]);

        foreach (string body in bodies)
        {
            _ = await this.AppendAsync(organization, room, members[0], body).ConfigureAwait(true);
        }

        return (room, members);
    }

    private async Task<MessageRecord> AppendAsync(OrganizationId organization, RoomId room, MemberId sender, string body)
    {
        ChatStoreAppendResult result = await _chat.AppendMessageAsync(
            organization,
            new ChatStoreAppendRequest
            {
                RoomId = room,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = sender,
                ClientMessageId = Guid.CreateVersion7(),
                Kind = MessageKind.User,
                Body = body,
                NowUtc = _time.GetUtcNow(),
            }).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!;
    }

    private MemberId SeedMember(OrganizationId organization)
    {
        DateTimeOffset now = _time.GetUtcNow();
        MemberId memberId = MemberId.NewVersion7();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = $"slug-{organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, now)).GetAwaiter().GetResult();
        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = memberId,
                DisplayName = "Member",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(OrganizationId organization, MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }
}
