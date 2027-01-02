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
using Nx.Abstractions.Storage;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Fixtures;
using Nx.Application.Tests.Identity.Members;
using Nx.Application.Tests.Retention;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Storage;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Server-side forward of a stored attachment: the object row is cloned into the destination room.</summary>
public sealed class AttachmentForwardServiceTests
{
    private const string Key = "organization/attachments/shared-blob";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _store;
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly ChatTestServices _chat;
    private readonly HashSet<StorageObjectId> _referenced = [];
    private readonly HashSet<(MemberId Sender, Guid ClientId)> _sent = [];
    private long _destinationSeqBefore;

    public AttachmentForwardServiceTests()
    {
        _store = new InMemoryChatStore(_time, _identity);
        this.Seed(_alice, "Alice", OrganizationRole.Owner);
        this.Seed(_bob, "Bob", OrganizationRole.Member);
        _objects.ReferenceProbe = (_, id) => _referenced.Contains(id);
        _objects.ClientMessageProbe = (_, sender, clientId) => _sent.Contains((sender, clientId));
        _chat = ChatTestServicesFactory.Create(_store, _identity, new MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher(), _time, _objects);
    }

    [Fact]
    public async Task Forward_MemberOfBothRooms_ClonesRowIntoDestinationAndSendsMessageWithCloneId()
    {
        (RoomId source, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();

        SendMessageResult result = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        StorageObjectRecord clone = (await _objects.GetObjectAsync(_organization, new StorageObjectId(clientId)).ConfigureAwait(true))!;
        Assert.Equal(destination, clone.RoomId);
        Assert.Equal(Key, clone.ObjectKey);
        Assert.Equal(StorageObjectStatus.Committed, clone.Status);
        Assert.Equal(_alice, clone.UploaderId);
        MessageRecord message = _store.GetStoredMessage(_organization, destination, result.MessageId)!;
        Assert.Equal(clone.Id, message.AttachmentObjectId);
        Assert.Equal(sourceObject, await _objects.GetObjectAsync(_organization, sourceObject.Id).ConfigureAwait(true));
        Assert.NotEqual(source, destination);
    }

    [Fact]
    public async Task Forward_RetriedWithSameClientMessageId_ReusesTheClone()
    {
        (_, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();

        SendMessageResult first = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);
        SendMessageResult second = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(2, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task Forward_CrossOrganizationObject_ReturnsNotFoundAndWritesNothing()
    {
        (_, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        StorageObjectRecord foreign = sourceObject with { OrganizationId = other, Id = StorageObjectId.NewVersion7() };
        await _objects.CreatePendingObjectAsync(other, foreign).ConfigureAwait(true);

        SendMessageResult result = await this.ForwardAsync(_alice, destination, foreign.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        this.AssertNothingWritten(destination);
    }

    [Fact]
    public async Task Forward_CallerNotMemberOfSourceRoom_ReturnsNotFoundAndWritesNothing()
    {
        (RoomId source, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Assert.NotEqual(default, source);

        // Bob belongs to the destination only.
        SendMessageResult result = await this.ForwardAsync(_bob, destination, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        this.AssertNothingWritten(destination);
    }

    [Fact]
    public async Task Forward_SourceRoomSharingBlocked_ReturnsForbiddenAndWritesNothing()
    {
        (RoomId source, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice), source, true).ConfigureAwait(true));

        SendMessageResult result = await this.ForwardAsync(_alice, destination, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        this.AssertNothingWritten(destination);
    }

    [Fact]
    public async Task Forward_SourceObjectRecalled_ReturnsNotFoundAndWritesNothing()
    {
        (_, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        await _objects.CreatePendingObjectAsync(_organization, sourceObject with { Status = StorageObjectStatus.Recalled }).ConfigureAwait(true);

        SendMessageResult result = await this.ForwardAsync(_alice, destination, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        this.AssertNothingWritten(destination);
    }

    [Fact]
    public async Task Forward_OmniMediaObject_ReturnsInvalid()
    {
        (_, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        await _objects.CreatePendingObjectAsync(_organization, sourceObject with { Purpose = StorageObjectPurpose.OmniMedia }).ConfigureAwait(true);

        SendMessageResult result = await this.ForwardAsync(_alice, destination, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        this.AssertNothingWritten(destination);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forward_AFileTheCallerCleared_ReturnsNotFoundAndWritesNothing(bool forEveryone)
    {
        (RoomId source, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _chat.AddRoomMembersAsync(this.Ctx(_alice), source, [_bob]).ConfigureAwait(true));
        SendMessageResult original = await this.SendOriginalAsync(source, sourceObject).ConfigureAwait(true);
        long seq = _store.GetStoredMessage(_organization, source, original.MessageId)!.RoomSeq;
        OpStatus cleared = forEveryone
            ? await _chat.ClearHistoryForEveryoneAsync(this.Ctx(_alice), source, seq).ConfigureAwait(true)
            : await _chat.ClearRoomHistoryAsync(this.Ctx(_alice), source, seq).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, cleared);
        _destinationSeqBefore = _store.GetRoomLastSeq(_organization, destination);

        SendMessageResult result = await this.ForwardAsync(_alice, destination, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        this.AssertNothingWritten(destination);
        // No new link either, while somebody who did not clear it still gets one.
        Assert.Equal(OpStatus.NotFound, (await this.DownloadAsync(sourceObject.Id).ConfigureAwait(true)).Status);
        OpStatus others = (await this.DownloadAsync(sourceObject.Id, _bob).ConfigureAwait(true)).Status;
        Assert.Equal(forEveryone ? OpStatus.NotFound : OpStatus.Ok, others);
    }

    [Fact]
    public async Task Download_InAClearedRoom_StillGivesAFileNoMessageHolds()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        _ = await this.ForwardAsync(_alice, source, StorageObjectId.Empty, Guid.CreateVersion7()).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _chat.ClearRoomHistoryAsync(this.Ctx(_alice), source, _store.GetRoomLastSeq(_organization, source)).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, (await this.DownloadAsync(sourceObject.Id).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Forward_AfterSourceRecall_ForwardedCopyStaysCommitted()
    {
        (RoomId source, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        SendMessageResult forwarded = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, forwarded.Status);
        SendMessageResult original = await _chat.SendMessageAsync(
            this.Ctx(_alice),
            new SendMessageCommand { RoomId = source, ClientMessageId = Guid.CreateVersion7(), Body = "orig", AttachmentObjectId = sourceObject.Id }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, original.Status);

        Assert.Equal(OpStatus.Ok, await _chat.RecallMessageAsync(this.Ctx(_alice), source, original.MessageId).ConfigureAwait(true));
        await _objects.CreatePendingObjectAsync(_organization, sourceObject with { Status = StorageObjectStatus.Recalled }).ConfigureAwait(true);

        StorageObjectRecord clone = (await _objects.GetObjectAsync(_organization, new StorageObjectId(clientId)).ConfigureAwait(true))!;
        Assert.Equal(StorageObjectStatus.Committed, clone.Status);
        Assert.Equal(clone.Id, _store.GetStoredMessage(_organization, destination, forwarded.MessageId)!.AttachmentObjectId);
    }

    [Fact]
    public async Task SameRoomForward_OfReferencedObject_ClonesDistinctRowAndBothStayDownloadable()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        SendMessageResult original = await this.SendOriginalAsync(source, sourceObject).ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();

        SendMessageResult forwarded = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, forwarded.Status);
        StorageObjectId cloneId = new(clientId);
        StorageObjectRecord clone = (await _objects.GetObjectAsync(_organization, cloneId).ConfigureAwait(true))!;
        Assert.NotEqual(sourceObject.Id, clone.Id);
        Assert.Equal(source, clone.RoomId);
        Assert.Equal(Key, clone.ObjectKey);
        Assert.Equal(cloneId, _store.GetStoredMessage(_organization, source, forwarded.MessageId)!.AttachmentObjectId);
        Assert.Equal(sourceObject.Id, _store.GetStoredMessage(_organization, source, original.MessageId)!.AttachmentObjectId);
        Assert.Equal(OpStatus.Ok, (await this.DownloadAsync(sourceObject.Id).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this.DownloadAsync(cloneId).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SameRoomForward_RecallOfEitherMessage_LeavesTheOtherRowCommitted()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        SendMessageResult original = await this.SendOriginalAsync(source, sourceObject).ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        SendMessageResult forwarded = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);

        // Recalling the original retires only the source row (as the real store does).
        Assert.Equal(OpStatus.Ok, await _chat.RecallMessageAsync(this.Ctx(_alice), source, original.MessageId).ConfigureAwait(true));
        await _objects.CreatePendingObjectAsync(_organization, sourceObject with { Status = StorageObjectStatus.Recalled }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await this.DownloadAsync(new StorageObjectId(clientId)).ConfigureAwait(true)).Status);
        Assert.Equal(new StorageObjectId(clientId), _store.GetStoredMessage(_organization, source, forwarded.MessageId)!.AttachmentObjectId);

        // And the other way around: recalling the forward retires only the clone row.
        Assert.Equal(OpStatus.Ok, await _chat.RecallMessageAsync(this.Ctx(_alice), source, forwarded.MessageId).ConfigureAwait(true));
        StorageObjectRecord clone = (await _objects.GetObjectAsync(_organization, new StorageObjectId(clientId)).ConfigureAwait(true))!;
        await _objects.CreatePendingObjectAsync(_organization, clone with { Status = StorageObjectStatus.Recalled }).ConfigureAwait(true);
        await _objects.CreatePendingObjectAsync(_organization, sourceObject).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await this.DownloadAsync(sourceObject.Id).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SameRoomSend_OfUnreferencedObject_IsAnOrdinarySendWithoutClone()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);

        SendMessageResult result = await this.ForwardAsync(_alice, source, sourceObject.Id, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(1, _objects.CountObjects(_organization));
        Assert.Equal(sourceObject.Id, _store.GetStoredMessage(_organization, source, result.MessageId)!.AttachmentObjectId);
    }

    [Fact]
    public async Task Retry_OfFreshSameRoomSend_AfterMessageExists_CreatesNoStorageRowAndReturnsSameMessage()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        SendMessageResult first = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);
        _ = _referenced.Add(sourceObject.Id);

        SendMessageResult retry = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, retry.Status);
        Assert.Equal(first.MessageId, retry.MessageId);
        Assert.Equal(1, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task Retry_OfForward_ReusesCloneAndCreatesNoExtraRow()
    {
        (_, RoomId destination, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        _ = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);

        _ = await this.ForwardAsync(_alice, destination, sourceObject.Id, clientId).ConfigureAwait(true);

        Assert.Equal(2, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task RecalledOnlyReferencingMessage_AfterRetry_PurgeDeletesTheBlob()
    {
        (RoomId source, _, StorageObjectRecord sourceObject) = await this.ArrangeAsync().ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        _ = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);
        _ = _referenced.Add(sourceObject.Id);
        _ = await this.ForwardAsync(_alice, source, sourceObject.Id, clientId).ConfigureAwait(true);
        _objects.QueueForDeletion(_organization, sourceObject.Id, _time.GetUtcNow());
        FakeStoredObjectClient inspector = new();
        RetentionPurgeService purge = new(
            NSubstitute.Substitute.For<Nx.Abstractions.Persistence.Retention.IRetentionStore>(),
            _objects,
            inspector,
            new GlobalRetentionPolicyProvider(Nx.Domain.Retention.RetentionPolicy.Defaults),
            _time,
            RetentionFailureLogger.Instance);

        _ = await purge.PurgeOrganizationAsync(_organization, default).ConfigureAwait(true);

        Assert.Equal([Key], inspector.DeletedKeys);
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    private async Task<SendMessageResult> SendOriginalAsync(RoomId room, StorageObjectRecord obj)
    {
        SendMessageResult sent = await this.ForwardAsync(_alice, room, obj.Id, Guid.CreateVersion7()).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sent.Status);
        _ = _referenced.Add(obj.Id);
        return sent;
    }

    private Task<RequestObjectDownloadTicketOutcome> DownloadAsync(StorageObjectId id, MemberId? caller = null)
        => new StorageService(_objects, _store, _store, _identity, new HmacKeccakStorageTicketSigner("forward-test-storage-secret-key-2026"), _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota())
            .RequestDownloadAsync(this.Ctx(caller ?? _alice), id);

    private void AssertNothingWritten(RoomId destination)
    {
        Assert.Equal(1, _objects.CountObjects(_organization));
        Assert.Equal(_destinationSeqBefore, _store.GetRoomLastSeq(_organization, destination));
    }

    private async Task<SendMessageResult> ForwardAsync(MemberId sender, RoomId destination, StorageObjectId objectId, Guid clientId)
    {
        SendMessageResult result = await _chat.SendMessageAsync(
            this.Ctx(sender),
            new SendMessageCommand { RoomId = destination, ClientMessageId = clientId, Body = "fwd", AttachmentObjectId = objectId }).ConfigureAwait(false);
        if (result.Status == OpStatus.Ok)
        {
            _ = _sent.Add((sender, clientId));
        }

        return result;
    }

    private async Task<(RoomId Source, RoomId Destination, StorageObjectRecord SourceObject)> ArrangeAsync()
    {
        RequestContext alice = this.Ctx(_alice);
        OpenRoomResult source = await _chat.CreateChannelAsync(alice, new CreateChannelCommand { Name = "Source", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        OpenRoomResult destination = await _chat.CreateChannelAsync(alice, new CreateChannelCommand { Name = "Destination", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, source.Status);
        Assert.Equal(OpStatus.Ok, destination.Status);
        Assert.Equal(OpStatus.Ok, await _chat.AddRoomMembersAsync(alice, destination.RoomId, [_bob]).ConfigureAwait(true));
        StorageObjectRecord record = new()
        {
            OrganizationId = _organization,
            Id = StorageObjectId.NewVersion7(),
            UploaderId = _alice,
            RoomId = source.RoomId,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = Key,
            OriginalFileName = "plan.pdf",
            ContentType = "application/pdf",
            SizeBytes = 42,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
            CommittedAt = _time.GetUtcNow(),
        };
        await _objects.CreatePendingObjectAsync(_organization, record).ConfigureAwait(true);
        _destinationSeqBefore = _store.GetRoomLastSeq(_organization, destination.RoomId);
        return (source.RoomId, destination.RoomId, record);
    }

    private void Seed(MemberId memberId, string name, OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = _organization.Value.ToString("N")[..8],
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, now);
        _identity.EnsureSystemRolesSeededAsync(_organization, roles).GetAwaiter().GetResult();
        string slug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = name,
                EmailNormalized = $"{name.ToLowerInvariant()}@example.com",
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    private RequestContext Ctx(MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. roles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            77,
            CancellationToken.None);
    }
}
