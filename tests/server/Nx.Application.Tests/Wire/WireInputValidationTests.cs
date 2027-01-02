// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Storage;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Storage;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Wire;

/// <summary>Wire timestamp and undefined-enum validation at the service/domain layer (no containers).</summary>
public sealed class WireInputValidationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly InMemoryStorageObjectStore _storage = new();
    private readonly IRealtimePublisher _realtime = Substitute.For<IRealtimePublisher>();
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();

    public WireInputValidationTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatTestServicesFactory.Create(_chat, _identity, _realtime, _time, _storage);
        this.SeedMember(_organization, _alice);
    }

    [Theory]
    [InlineData(0L, true, false)]
    [InlineData(1L, true, true)]
    [InlineData(WireTimestamp.MaxUnixMs, true, true)]
    [InlineData(WireTimestamp.MaxUnixMs + 1, false, false)]
    [InlineData(long.MaxValue, false, false)]
    [InlineData(-1L, false, false)]
    [InlineData(long.MinValue, false, false)]
    public void TryFromOptionalUnixMs_ReturnsExpected(long input, bool expectedOk, bool expectedValue)
    {
        bool ok = WireTimestamp.TryFromOptionalUnixMs(input, out DateTimeOffset? value);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value is not null);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilAboveMax_ReturnsInvalidAndWritesNothing()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        _realtime.ClearReceivedCalls();

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_organization, _alice), room, true, long.MaxValue, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        await _realtime.DidNotReceiveWithAnyArgs().PublishRoomListChangedAsync(default, default, default, default, ct: default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilMinusOne_StoresIndefiniteMute()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_organization, _alice), room, false, -1, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(ChatDomainPolicy.TryFromWireMutedUntilUnixMs(-1, out DateTimeOffset? muted));
        Assert.Equal(DateTimeOffset.MaxValue, muted);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilMax_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_organization, _alice), room, false, WireTimestamp.MaxUnixMs, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)3)]
    [InlineData((byte)255)]
    public async Task UpsertRoomBoardItemAsync_WithKindZeroOrUndefined_ReturnsInvalid(byte kind)
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        (OpStatus status, RoomBoardItemRecord? item) = await _service
            .UpsertRoomBoardItemAsync(Ctx(_organization, _alice), null, room, (RoomBoardItemKind)kind, "t", "c", null, false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Null(item);
    }

    [Fact]
    public async Task UpsertRoomBoardItemAsync_OnAFullBoard_AnswersConflictAfterTheOtherRefusals()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        RoomId other = await this.CreateRoomAsync().ConfigureAwait(true);
        RequestContext alice = Ctx(_organization, _alice);
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob);
        Assert.Equal(OpStatus.Ok, await _service.AddRoomMembersAsync(alice, room, [bob]).ConfigureAwait(true));
        // Members of this room may not add to its board.
        Assert.Equal(
            OpStatus.Ok,
            await _service.UpdateRoomManagementAsync(alice, room, RoomMemberPermissions.SendMessages, false, false, 0).ConfigureAwait(true));
        RoomBoardItemRecord first = null!;
        for (int i = 0; i < ChatDomainPolicy.MaxBoardItemsPerRoom; i++)
        {
            (OpStatus stored, RoomBoardItemRecord? item) = await this.UpsertNoteAsync(alice, null, room).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, stored);
            first ??= item!;
        }

        (_, RoomBoardItemRecord? elsewhere) = await this.UpsertNoteAsync(alice, null, other).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, (await this.UpsertNoteAsync(alice, null, room).ConfigureAwait(true)).Status);
        // An id the caller chose names no stored item: it creates none.
        Assert.Equal(OpStatus.NotFound, (await this.UpsertNoteAsync(alice, BoardItemId.NewVersion7(), room).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await this.UpsertNoteAsync(Ctx(_organization, bob), null, room).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.UpsertNoteAsync(alice, elsewhere!.Id, room).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this.UpsertNoteAsync(alice, first.Id, room).ConfigureAwait(true)).Status);
        (_, IReadOnlyList<RoomBoardItemRecord> items) = await _service.ListRoomBoardItemsAsync(alice, room).ConfigureAwait(true);
        Assert.Equal(ChatDomainPolicy.MaxBoardItemsPerRoom, items.Count);
    }

    private Task<(OpStatus Status, RoomBoardItemRecord? Item)> UpsertNoteAsync(RequestContext context, BoardItemId? itemId, RoomId room)
        => _service.UpsertRoomBoardItemAsync(context, itemId, room, RoomBoardItemKind.Note, "t", "c", null, false);

    [Fact]
    public async Task UpsertRoomBoardItemAsync_WithReminderKind_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        (OpStatus status, _) = await _service
            .UpsertRoomBoardItemAsync(Ctx(_organization, _alice), null, room, RoomBoardItemKind.Reminder, "t", "c", s_now.AddDays(1), false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task CreateChannelAsync_WithUndefinedPostPolicy_ReturnsInvalidAndCreatesNoRoom()
    {
        OpenRoomResult result = await _service
            .CreateChannelAsync(Ctx(_organization, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "bad-policy", PostPolicy = (RoomPostPolicy)byte.MaxValue })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.True(result.RoomId.IsEmpty);
    }

    [Fact]
    public async Task UpdateRoomManagementAsync_WithUnknownPermissionBits_ReturnsInvalid()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service
            .UpdateRoomManagementAsync(Ctx(_organization, _alice), room, (RoomMemberPermissions)(1 << 8), false, true, 0)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task UpdateRoomManagementAsync_WithAll_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service
            .UpdateRoomManagementAsync(Ctx(_organization, _alice), room, RoomMemberPermissions.All, false, true, 0)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task UpdateOwnProfileAsync_WithUndefinedGender_ReturnsInvalid_AndUnspecifiedIsNotInvalid()
    {
        MemberAccountService accounts = new(_identity, _identity, _identity, _identity, _realtime, _time, _storage, new InMemoryPushDeviceRegistry(), _identity);

        MemberProfileOutcome bad = await accounts
            .UpdateOwnProfileAsync(Ctx(_organization, _alice), new UpdateOwnProfileCommand { DisplayName = "Alice", Gender = (MemberGender)9 })
            .ConfigureAwait(true);
        MemberProfileOutcome good = await accounts
            .UpdateOwnProfileAsync(Ctx(_organization, _alice), new UpdateOwnProfileCommand { DisplayName = "Alice", Gender = MemberGender.Unspecified })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, bad.Status);
        Assert.NotEqual(OpStatus.Invalid, good.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task RequestUploadAsync_WithPurposeZeroOrUndefined_ReturnsInvalid(int purpose)
    {
        StorageService storage = new(_storage, _chat, _chat, _identity, new HmacKeccakStorageTicketSigner("unit-test-storage-secret-key-2026"), _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());

        RequestObjectUploadTicketOutcome outcome = await storage
            .RequestUploadAsync(
                Ctx(_organization, _alice),
                new RequestObjectUploadTicketCommand { Purpose = (StorageObjectPurpose)purpose, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 },
                CancellationToken.None)
            .ConfigureAwait(true);
        RequestObjectUploadTicketOutcome omni = await storage
            .RequestUploadAsync(
                Ctx(_organization, _alice),
                new RequestObjectUploadTicketCommand { Purpose = StorageObjectPurpose.OmniMedia, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 },
                CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Equal(OpStatus.Forbidden, omni.Status);
    }

    private async Task<RoomId> CreateRoomAsync()
    {
        OpenRoomResult room = await _service
            .CreateChannelAsync(Ctx(_organization, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = $"room-{Guid.NewGuid():N}"[..20] })
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, room.Status);
        return room.RoomId;
    }

    private static RequestContext Ctx(OrganizationId organization, MemberId member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1,
            CancellationToken.None);
    }

    private void SeedMember(OrganizationId organization, MemberId member)
    {
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = $"slug-{organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).GetAwaiter().GetResult();
        _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = s_now,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).GetAwaiter().GetResult();
    }
}
