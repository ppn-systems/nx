// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Identity.Members;
using Nx.Application.Storage;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

public sealed class StorageAndManagementTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly InMemoryStorageObjectStore _storageStore = new();
    private readonly NoOpRealtimePublisher _realtime = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));
    private readonly HmacKeccakStorageTicketSigner _ticketSigner = new("unit-test-storage-secret-key-2026");

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _malloryB = MemberId.NewVersion7();

    public StorageAndManagementTests()
    {
        _chatStore = new InMemoryChatStore(_time, _identityStore);
        this.SeedMember(_organizationA, _alice, "Alice", OrganizationRole.Owner);
        this.SeedMember(_organizationA, _bob, "Bob", OrganizationRole.Member);
        this.SeedMember(_organizationB, _malloryB, "Mallory", OrganizationRole.Owner);
    }

    [Fact]
    public async Task StorageService_UploadCompleteDownload_EnforcesOrganizationIsolation()
    {
        StorageService storage = new(
            _storageStore,
            _chatStore,
            _chatStore,
            _identityStore,
            _ticketSigner,
            _time,
            "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());

        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        RequestContext malloryCtx = CreateContext(_organizationB, _malloryB, OrganizationRole.Owner, 201);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(
            aliceCtx,
            new RequestObjectUploadTicketCommand
            {
                Purpose = StorageObjectPurpose.UserAvatar,
                OriginalFileName = "avatar.png",
                ContentType = "image/png",
                SizeBytes = 1024,
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, upload.Status);
        Assert.False(string.IsNullOrEmpty(upload.PresignTicket));
        Assert.Equal("http://127.0.0.1:8080", upload.SidecarBaseUrl);

        Assert.True(_ticketSigner.TryVerify(upload.PresignTicket, _time.GetUtcNow(), out StoragePresignTicket? parsed));
        Assert.NotNull(parsed);
        Assert.True(parsed.OrganizationId == _organizationA);

        OpStatus crossComplete = await storage.CompleteUploadAsync(malloryCtx, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossComplete);

        OpStatus okComplete = await storage.CompleteUploadAsync(aliceCtx, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, okComplete);

        RequestObjectDownloadTicketOutcome crossDownload = await storage.RequestDownloadAsync(malloryCtx, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossDownload.Status);

        RequestObjectDownloadTicketOutcome okDownload = await storage.RequestDownloadAsync(aliceCtx, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, okDownload.Status);
        Assert.False(string.IsNullOrEmpty(okDownload.PresignTicket));
    }

    [Fact]
    public async Task StorageService_RequestDownload_DataExportPurpose_IsNotFound()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _storageStore.CreatePendingObjectAsync(
            _organizationA,
            new StorageObjectRecord
            {
                OrganizationId = _organizationA,
                Id = id,
                UploaderId = _alice,
                Purpose = StorageObjectPurpose.DataExport,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(_organizationA, StorageObjectPurpose.DataExport, id),
                OriginalFileName = "member-export.zip",
                ContentType = "application/zip",
                SizeBytes = 10,
                Status = StorageObjectStatus.Committed,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(true);

        RequestObjectDownloadTicketOutcome download = await storage.RequestDownloadAsync(aliceCtx, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, download.Status);
        Assert.Contains("data-exports", StorageDomainPolicy.BuildObjectKey(_organizationA, StorageObjectPurpose.DataExport, id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StorageService_RequestUpload_DataExportPurpose_IsInvalid()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(
            aliceCtx,
            new RequestObjectUploadTicketCommand { Purpose = StorageObjectPurpose.DataExport, OriginalFileName = "x.zip", ContentType = "application/zip", SizeBytes = 10 },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, upload.Status);
    }

    [Fact]
    public async Task MemberAccountService_GetAndUpdateOwnProfile_PersistsFields()
    {
        MemberAccountService accounts = new(
            _identityStore,
            _identityStore,
            _identityStore,
            _identityStore,
            _realtime,
            _time,
            _storageStore, new InMemoryPushDeviceRegistry(), _identityStore);
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);

        UpdateOwnProfileCommand cmd = new()
        {
            DisplayName = "Alice Nguyen",
            BioDescription = "Software Lead",
            Gender = MemberGender.Female,
            BirthDay = 15,
            BirthMonth = 8,
            BirthYear = 1996,
            PhoneNumber = "0901234567",
        };

        MemberProfileOutcome updatedOutcome = await accounts.UpdateOwnProfileAsync(aliceCtx, cmd).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, updatedOutcome.Status);
        Assert.NotNull(updatedOutcome.Member);
        Assert.Equal("Alice Nguyen", updatedOutcome.Member.DisplayName);
        Assert.Equal("Software Lead", updatedOutcome.Member.BioDescription);
        Assert.Equal(MemberGender.Female, updatedOutcome.Member.Gender);
        Assert.Equal((byte)15, updatedOutcome.Member.BirthDay);

        MemberProfileOutcome fetchedOutcome = await accounts.GetMemberProfileAsync(aliceCtx, null).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, fetchedOutcome.Status);
        Assert.NotNull(fetchedOutcome.Member);
        Assert.Equal("0901234567", fetchedOutcome.Member.PhoneNumber);
    }

    [Fact]
    public async Task RoomManagementService_ProfilePermissionsPreferencesBoardAndSearch_WorkEndToEnd()
    {
        ChatTestServices chat = ChatTestServicesFactory.Create(_chatStore, _identityStore, _realtime, _time, _storageStore);
        ChatTestServices mgmt = chat;

        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        RequestContext bobCtx = CreateContext(_organizationA, _bob, OrganizationRole.Member, 102);

        OpenRoomResult created = await chat.CreateChannelAsync(
            aliceCtx,
            new CreateChannelCommand
            {
                Name = "Engineering",
                Topic = "Core",
                Kind = RoomKind.PublicChannel,
            }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, await chat.AddRoomMembersAsync(aliceCtx, created.RoomId, [_bob]).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await mgmt.SetRoomMemberRoleAsync(aliceCtx, created.RoomId, _bob, RoomMemberRole.Moderator).ConfigureAwait(true));

        Assert.Equal(
            OpStatus.Ok,
            await mgmt.UpdateRoomProfileAsync(aliceCtx, created.RoomId, "Eng Core", "Updated topic", null).ConfigureAwait(true));

        Assert.Equal(
            OpStatus.Ok,
            await mgmt.UpdateRoomManagementAsync(
                aliceCtx,
                created.RoomId,
                RoomMemberPermissions.SendMessages | RoomMemberPermissions.CreateNotesAndReminders,
                highlightAdminMessages: true,
                allowNewMemberHistory: false,
                disappearingSeconds: 86400).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await mgmt.SetRoomPreferenceAsync(bobCtx, created.RoomId, isPinned: true, mutedUntilUnixMs: -1, isHidden: true).ConfigureAwait(true));

        (OpStatus boardStatus, RoomBoardItemRecord? note) = await mgmt.UpsertRoomBoardItemAsync(
            bobCtx,
            itemId: null,
            roomId: created.RoomId,
            kind: RoomBoardItemKind.Note,
            title: "Sprint Goal",
            content: "Ship v1",
            dueAtUtc: null,
            isPinned: true).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, boardStatus);
        Assert.NotNull(note);

        (OpStatus listStatus, IReadOnlyList<RoomBoardItemRecord> board) = await mgmt.ListRoomBoardItemsAsync(aliceCtx, created.RoomId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, listStatus);
        _ = Assert.Single(board);

        _ = await chat.SendMessageAsync(
            aliceCtx,
            new SendMessageCommand
            {
                RoomId = created.RoomId,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "Deploy release candidate tomorrow",
            }).ConfigureAwait(true);

        (OpStatus searchStatus, IReadOnlyList<MessageRecord> searchHits) = await mgmt.SearchRoomMessagesAsync(
            bobCtx,
            created.RoomId,
            "release",
            senderMemberId: null,
            fromUtc: null,
            toUtc: null,
            limit: 20).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, searchStatus);
        _ = Assert.Single(searchHits);

        Assert.Equal(OpStatus.Ok, await mgmt.DeleteRoomBoardItemAsync(bobCtx, created.RoomId, note.Id).ConfigureAwait(true));
        (OpStatus afterDelStatus, IReadOnlyList<RoomBoardItemRecord> afterDelete) = await mgmt.ListRoomBoardItemsAsync(aliceCtx, created.RoomId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, afterDelStatus);
        Assert.Empty(afterDelete);

        Assert.Equal(OpStatus.Ok, await mgmt.ClearRoomHistoryAsync(bobCtx, created.RoomId, 10).ConfigureAwait(true));
        (OpStatus afterClrStatus, IReadOnlyList<MessageRecord> afterClear) = await mgmt.SearchRoomMessagesAsync(bobCtx, created.RoomId, "release", null, null, null, 20).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, afterClrStatus);
        Assert.Empty(afterClear);
    }

    private async Task<StorageObjectId> SeedCommittedOmniMediaAsync()
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _storageStore.CreatePendingObjectAsync(
            _organizationA,
            new StorageObjectRecord
            {
                OrganizationId = _organizationA,
                Id = id,
                UploaderId = _alice,
                Purpose = StorageObjectPurpose.OmniMedia,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(_organizationA, StorageObjectPurpose.OmniMedia, id),
                OriginalFileName = "x.png",
                ContentType = "image/png",
                SizeBytes = 10,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        Assert.True(await _storageStore.CommitObjectAsync(_organizationA, id, _alice, _time.GetUtcNow()).ConfigureAwait(false));
        return id;
    }

    [Fact]
    public async Task MemberAccountService_RejectsOmniMediaAsAvatarOrCover()
    {
        MemberAccountService accounts = new(_identityStore, _identityStore, _identityStore, _identityStore, _realtime, _time, _storageStore, new InMemoryPushDeviceRegistry(), _identityStore);
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        StorageObjectId media = await this.SeedCommittedOmniMediaAsync().ConfigureAwait(true);

        MemberProfileOutcome asAvatar = await accounts
            .UpdateOwnProfileAsync(aliceCtx, new UpdateOwnProfileCommand { DisplayName = "Alice", AvatarObjectId = media })
            .ConfigureAwait(true);
        MemberProfileOutcome asCover = await accounts
            .UpdateOwnProfileAsync(aliceCtx, new UpdateOwnProfileCommand { DisplayName = "Alice", CoverObjectId = media })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, asAvatar.Status);
        Assert.Equal(OpStatus.Invalid, asCover.Status);
    }

    [Fact]
    public async Task RoomMessagingService_RejectsOmniMediaAsAttachment()
    {
        ChatTestServices chat = ChatTestServicesFactory.Create(_chatStore, _identityStore, _realtime, _time, _storageStore);
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        OpenRoomResult room = await chat.CreateChannelAsync(aliceCtx, new CreateChannelCommand { Name = "Media", Topic = "t", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        StorageObjectId media = await this.SeedCommittedOmniMediaAsync().ConfigureAwait(true);

        SendMessageResult sent = await chat.SendMessageAsync(
            aliceCtx,
            new SendMessageCommand { RoomId = room.RoomId, ClientMessageId = Guid.CreateVersion7(), Body = "pic", AttachmentObjectId = media }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, sent.Status);
    }

    [Fact]
    public async Task RoomModerationService_RejectsOmniMediaAsRoomAvatar()
    {
        ChatTestServices chat = ChatTestServicesFactory.Create(_chatStore, _identityStore, _realtime, _time, _storageStore);
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);
        OpenRoomResult room = await chat.CreateChannelAsync(aliceCtx, new CreateChannelCommand { Name = "Media", Topic = "t", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        StorageObjectId media = await this.SeedCommittedOmniMediaAsync().ConfigureAwait(true);

        OpStatus status = await chat.UpdateRoomProfileAsync(aliceCtx, room.RoomId, "Media", "t", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task StorageService_OmniMediaUpload_IsRefusedForEveryone()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(
            aliceCtx,
            new RequestObjectUploadTicketCommand { Purpose = StorageObjectPurpose.OmniMedia, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, upload.Status);
        Assert.Null(await _storageStore.GetObjectAsync(_organizationA, upload.ObjectId).ConfigureAwait(true));
    }

    [Fact]
    public async Task StorageService_RoomlessChatAttachment_RequiresTheOmnichannelHandlePermission()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestObjectUploadTicketCommand command = new() { Purpose = StorageObjectPurpose.ChatAttachment, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 };

        RequestObjectUploadTicketOutcome allowed = await storage
            .RequestUploadAsync(WithPermissions(_organizationA, _bob, Permissions.OmnichannelConversationHandle), command, CancellationToken.None)
            .ConfigureAwait(true);
        RequestObjectUploadTicketOutcome denied = await storage
            .RequestUploadAsync(WithPermissions(_organizationA, _bob), command, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, allowed.Status);
        Assert.NotEqual(OpStatus.Ok, denied.Status);
        StorageObjectRecord? pending = await _storageStore.GetObjectAsync(_organizationA, allowed.ObjectId).ConfigureAwait(true);
        Assert.Null(pending!.RoomId);
        Assert.Equal(StorageObjectPurpose.ChatAttachment, pending.Purpose);
    }

    [Fact]
    public async Task StorageService_OmniMediaDownload_FollowsConversationVisibility()
    {
        Guid account = Guid.CreateVersion7();
        Guid conversationId = Guid.CreateVersion7();
        InMemoryOmnichannelStore omni = new();
        InMemoryRoutingStore routing = new(omni, _time);
        StorageObjectId photo = this.SeedOmniPhoto(omni, account, conversationId, assignee: _bob);
        _ = await routing.SaveSettingsAsync(
            _organizationA,
            RoutingSettings.CreateDefault(account) with { Visibility = VisibilityMode.AssignedOnly },
            [],
            resetCycle: false,
            _alice).ConfigureAwait(true);
        StorageService storage = new(
            _storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", new MediaAccess(omni, routing), null, TestDependencies.Quota());
        MemberId stranger = MemberId.NewVersion7();
        this.SeedMember(_organizationA, stranger, "Stranger", OrganizationRole.Member);

        RequestObjectDownloadTicketOutcome assignee = await storage.RequestDownloadAsync(WithPermissions(_organizationA, _bob, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true);
        RequestObjectDownloadTicketOutcome notAssigned = await storage.RequestDownloadAsync(WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true);
        RequestObjectDownloadTicketOutcome supervisor = await storage
            .RequestDownloadAsync(WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), photo)
            .ConfigureAwait(true);
        RequestObjectDownloadTicketOutcome noReadPermission = await storage.RequestDownloadAsync(WithPermissions(_organizationA, _bob), photo).ConfigureAwait(true);
        RequestObjectDownloadTicketOutcome otherOrganization = await storage
            .RequestDownloadAsync(WithPermissions(_organizationB, _malloryB, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), photo)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, assignee.Status);
        Assert.Equal(OpStatus.NotFound, notAssigned.Status);
        Assert.Equal(OpStatus.Ok, supervisor.Status);
        Assert.Equal(OpStatus.NotFound, noReadPermission.Status);
        Assert.Equal(OpStatus.NotFound, otherOrganization.Status);
    }

    [Fact]
    public async Task StorageService_UnreferencedOmniMedia_IsNotDownloadable()
    {
        InMemoryOmnichannelStore omni = new();
        StorageObjectId orphan = StorageObjectId.NewVersion7();
        omni.SeedMediaObject(this.NewOmniMedia(orphan));
        StorageService storage = new(
            _storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", new MediaAccess(omni, new InMemoryRoutingStore(omni, _time)), null, TestDependencies.Quota());

        RequestObjectDownloadTicketOutcome outcome = await storage
            .RequestDownloadAsync(WithPermissions(_organizationA, _bob, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), orphan)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, outcome.Status);
    }

    [Fact]
    public async Task MediaAccess_CanRead_WithoutAssignPermission_FollowsVisibility_NeverOpen()
    {
        Guid account = Guid.CreateVersion7();
        InMemoryOmnichannelStore omni = new();
        InMemoryRoutingStore routing = new(omni, _time);
        StorageObjectId photo = this.SeedOmniPhoto(omni, account, Guid.CreateVersion7(), assignee: _bob);
        StorageObjectId orphan = StorageObjectId.NewVersion7();
        omni.SeedMediaObject(this.NewOmniMedia(orphan));
        _ = await routing.SaveSettingsAsync(
            _organizationA,
            RoutingSettings.CreateDefault(account) with { Visibility = VisibilityMode.AssignedOnly },
            [],
            resetCycle: false,
            _alice).ConfigureAwait(true);
        MediaAccess access = new(omni, routing);
        MemberId stranger = MemberId.NewVersion7();

        Assert.False(await access.CanReadAsync(WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true));
        Assert.True(await access.CanReadAsync(WithPermissions(_organizationA, _bob, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true));
        Assert.True(await access.CanReadAsync(
            WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), photo).ConfigureAwait(true));
        Assert.False(await access.CanReadAsync(
            WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), orphan).ConfigureAwait(true));
    }

    [Fact]
    public async Task MediaAccess_CanRead_ReadsSettingsOncePerChannelAccount()
    {
        Guid account = Guid.CreateVersion7();
        InMemoryOmnichannelStore omni = new();
        InMemoryRoutingStore inner = new(omni, _time);
        StorageObjectId photo = this.SeedOmniPhoto(omni, account, Guid.CreateVersion7(), assignee: _bob);
        this.SeedExtraReference(omni, account, photo, _bob);
        this.SeedExtraReference(omni, account, photo, _bob);
        _ = await inner.SaveSettingsAsync(
            _organizationA, RoutingSettings.CreateDefault(account) with { Visibility = VisibilityMode.AssignedOnly }, [], resetCycle: false, _alice).ConfigureAwait(true);
        MemberId stranger = MemberId.NewVersion7();

        CountingRoutingSettingsStore counting = new(inner);
        Assert.False(await new MediaAccess(omni, counting).CanReadAsync(WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true));
        Assert.Equal(1, counting.GetSettingsCalls);

        Guid secondAccount = Guid.CreateVersion7();
        this.SeedExtraReference(omni, secondAccount, photo, _bob);
        _ = await inner.SaveSettingsAsync(
            _organizationA, RoutingSettings.CreateDefault(secondAccount) with { Visibility = VisibilityMode.AssignedOnly }, [], resetCycle: false, _alice).ConfigureAwait(true);
        CountingRoutingSettingsStore fresh = new(inner);
        MediaAccess access = new(omni, fresh);
        Assert.False(await access.CanReadAsync(WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true));
        Assert.Equal(2, fresh.GetSettingsCalls);
        Assert.True(await access.CanReadAsync(WithPermissions(_organizationA, _bob, Permissions.OmnichannelConversationRead), photo).ConfigureAwait(true));
    }

    [Fact]
    public async Task MediaAccess_CanRead_AssignerAndUnreferenced_DoNotReadSettings()
    {
        Guid account = Guid.CreateVersion7();
        InMemoryOmnichannelStore omni = new();
        CountingRoutingSettingsStore counting = new(new InMemoryRoutingStore(omni, _time));
        StorageObjectId photo = this.SeedOmniPhoto(omni, account, Guid.CreateVersion7(), assignee: _bob);
        StorageObjectId orphan = StorageObjectId.NewVersion7();
        omni.SeedMediaObject(this.NewOmniMedia(orphan));
        MediaAccess access = new(omni, counting);
        MemberId stranger = MemberId.NewVersion7();

        Assert.True(await access.CanReadAsync(
            WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), photo).ConfigureAwait(true));
        Assert.False(await access.CanReadAsync(
            WithPermissions(_organizationA, stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), orphan).ConfigureAwait(true));
        Assert.False(await access.CanReadAsync(WithPermissions(_organizationA, _bob), photo).ConfigureAwait(true));

        Assert.Equal(0, counting.GetSettingsCalls);
    }

    private void SeedExtraReference(InMemoryOmnichannelStore omni, Guid account, StorageObjectId photo, MemberId assignee)
    {
        omni.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _alice,
        });
        Guid conversationId = Guid.CreateVersion7();
        omni.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = _organizationA,
                Id = conversationId,
                ChannelAccountId = account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-" + conversationId.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = [assignee.Value],
            },
            "Khách");
        _ = omni.SeedInboundMessage(_organizationA, conversationId, "photo", _time.GetUtcNow(), photo.Value);
    }

    private sealed class CountingRoutingSettingsStore : IRoutingSettingsStore
    {
        private readonly InMemoryRoutingStore _inner;

        public CountingRoutingSettingsStore(InMemoryRoutingStore inner) => _inner = inner;

        public int GetSettingsCalls { get; private set; }

        public Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
        {
            this.GetSettingsCalls++;
            return _inner.GetSettingsAsync(organizationId, channelAccountId, ct);
        }

        public Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => _inner.GetAgentsAsync(organizationId, channelAccountId, ct);

        public Task<IReadOnlyList<Guid>> ListPoolMemberIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
            => _inner.ListPoolMemberIdsAsync(organizationId, channelAccountIds, ct);

        public Task<RoutingSettings?> SaveSettingsAsync(
            OrganizationId organizationId,
            RoutingSettings settings,
            IReadOnlyList<RoutingAgent> agents,
            bool resetCycle,
            MemberId updatedBy,
            CancellationToken ct = default)
            => _inner.SaveSettingsAsync(organizationId, settings, agents, resetCycle, updatedBy, ct);

        public Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => _inner.ResetCycleAsync(organizationId, channelAccountId, ct);
    }

    private StorageObjectId SeedOmniPhoto(InMemoryOmnichannelStore omni, Guid account, Guid conversationId, MemberId assignee)
    {
        omni.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _alice,
        });
        omni.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = _organizationA,
                Id = conversationId,
                ChannelAccountId = account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
                AssigneeMemberIds = [assignee.Value],
            },
            "Khách");
        StorageObjectId photo = StorageObjectId.NewVersion7();
        omni.SeedMediaObject(this.NewOmniMedia(photo));
        _ = omni.AppendOutboundMessageAsync(
            _organizationA, conversationId, Guid.CreateVersion7(), _alice, string.Empty, new ChannelAttachment(photo.Value, "p.png", "image/png", 5), null, false, []).GetAwaiter().GetResult();
        return photo;
    }

    private StorageObjectRecord NewOmniMedia(StorageObjectId id)
        => new()
        {
            OrganizationId = _organizationA,
            Id = id,
            UploaderId = default,
            Purpose = StorageObjectPurpose.OmniMedia,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(_organizationA, StorageObjectPurpose.OmniMedia, id),
            OriginalFileName = "p.png",
            ContentType = "image/png",
            SizeBytes = 5,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        };

    private static RequestContext WithPermissions(OrganizationId organization, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    [Fact]
    public async Task DisappearingMessage_SearchVisibility_FollowsInjectedClockAtExpiryBoundary()
    {
        ChatTestServices chat = ChatTestServicesFactory.Create(_chatStore, _identityStore, _realtime, _time, _storageStore);
        RequestContext aliceCtx = CreateContext(_organizationA, _alice, OrganizationRole.Owner, 101);

        OpenRoomResult created = await chat.CreateChannelAsync(
            aliceCtx,
            new CreateChannelCommand { Name = "Ephemeral", Topic = "Expiry", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(
            OpStatus.Ok,
            await chat.UpdateRoomManagementAsync(
                aliceCtx,
                created.RoomId,
                RoomMemberPermissions.SendMessages,
                highlightAdminMessages: false,
                allowNewMemberHistory: false,
                disappearingSeconds: 86400).ConfigureAwait(true));
        _ = await chat.SendMessageAsync(
            aliceCtx,
            new SendMessageCommand { RoomId = created.RoomId, ClientMessageId = Guid.CreateVersion7(), Body = "ephemeral boundary probe" }).ConfigureAwait(true);

        _ = Assert.Single(await SearchAsync().ConfigureAwait(true));

        _time.Advance(TimeSpan.FromSeconds(86400) - TimeSpan.FromMilliseconds(1));
        _ = Assert.Single(await SearchAsync().ConfigureAwait(true));

        _time.Advance(TimeSpan.FromMilliseconds(2));
        Assert.Empty(await SearchAsync().ConfigureAwait(true));

        async Task<IReadOnlyList<MessageRecord>> SearchAsync()
        {
            (OpStatus status, IReadOnlyList<MessageRecord> hits) = await chat.SearchRoomMessagesAsync(
                aliceCtx, created.RoomId, "probe", senderMemberId: null, fromUtc: null, toUtc: null, limit: 20).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, status);
            return hits;
        }
    }

    private void SeedMember(OrganizationId organizationId, MemberId memberId, string displayName, OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = organizationId.Value.ToString("N")[..8],
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, now);
        _identityStore.EnsureSystemRolesSeededAsync(organizationId, systemRoles).GetAwaiter().GetResult();

        string slug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        RoleId roleId = systemRoles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        string email = $"{displayName.ToLowerInvariant().Replace(' ', '.')}@example.com";

        _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    private static RequestContext CreateContext(
        OrganizationId organizationId,
        MemberId memberId,
        OrganizationRole role,
        ulong connectionKey)
    {
        string targetSlug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, targetSlug, StringComparison.Ordinal))];
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(assigned);

        return new RequestContext(
            organizationId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            permissions,
            1,
            connectionKey,
            CancellationToken.None);
    }

    private sealed class NoOpRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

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
            EffectivePermissionSet permissionSet,
            int rbacVersion,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
