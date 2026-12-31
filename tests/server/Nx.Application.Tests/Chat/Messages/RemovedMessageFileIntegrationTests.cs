// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.DataSubjects;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Testcontainers evidence for a message whose file was removed: every read hides the file, and only there.</summary>
[Trait("Category", "Integration")]
public sealed class RemovedMessageFileIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Theory]
    [InlineData("hoa-don-gia.png", "image/png", "hoa-don-gia.png", RemovedFileKind.Picture, LastMessageAttachmentKind.RemovedPicture)]
    [InlineData("hop-dong-gia.pdf", "application/pdf", "Đã gửi tệp (hop-dong-gia.pdf)", RemovedFileKind.File, LastMessageAttachmentKind.RemovedFile)]
    public async Task RemovedFile_IsHiddenFromEveryRead_OfItsOrganizationOnly(
        string fileName, string contentType, string body, RemovedFileKind kind, LastMessageAttachmentKind summaryKind)
    {
        (OrganizationId first, List<MemberId> firstMembers, RoomId firstRoom, Guid firstMessage) = await this.SendAsync("rm-a", fileName, contentType, body).ConfigureAwait(true);
        (OrganizationId second, List<MemberId> secondMembers, RoomId secondRoom, Guid secondMessage) = await this.SendAsync("rm-b", fileName, contentType, body).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"UPDATE message SET attachment_removed_at = now(), attachment_removed_by = '{firstMembers[0].Value}' WHERE id = '{firstMessage}'").ConfigureAwait(true);

        MessageRecord removed = Assert.Single((await _db.Timeline.GetRoomHistoryBeforeAsync(first, firstRoom, firstMembers[1], long.MaxValue, 10).ConfigureAwait(true)).Messages);
        Assert.Equal((kind, string.Empty, string.Empty, string.Empty, 0L), (removed.RemovedFile, removed.Body, removed.AttachmentFileName, removed.AttachmentContentType, removed.AttachmentSizeBytes));
        _ = Assert.NotNull(removed.AttachmentObjectId);

        RoomSummaryRecord summary = Assert.Single(await _db.Timeline.SyncRoomsAsync(first, firstMembers[1]).ConfigureAwait(true));
        Assert.Equal((summaryKind, string.Empty), (summary.LastMessageAttachment, summary.LastMessagePreview));

        PostgresMessageSearchStore search = new(_db.Runtime);
        Assert.Empty(await search.SearchRoomMessagesAsync(first, firstRoom, firstMembers[1], "gia", null, null, null, 10).ConfigureAwait(true));
        Assert.Empty(await search.SearchMessagesAllRoomsAsync(first, firstMembers[1], "gia", null, null, null, 10).ConfigureAwait(true));

        MessageMutationResult edit = await new PostgresMessageMutationStore(_db.Runtime)
            .EditMessageAsync(first, firstRoom, new MessageId(firstMessage), firstMembers[0], "nội dung mới", _db.Now).ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.NotEditable, edit.Status);

        IReadOnlyList<DataSubjectExportMessage> exported = await new PostgresDataSubjectExportReader(_db.Admin)
            .ListExportMessagesAsync(first, firstMembers[0], DateTimeOffset.UnixEpoch, Guid.Empty, 10).ConfigureAwait(true);
        _ = Assert.NotNull(Assert.Single(exported).AttachmentRemovedAt);

        // The other organization sent the same file name and lost nothing.
        MessageRecord kept = Assert.Single((await _db.Timeline.GetRoomHistoryBeforeAsync(second, secondRoom, secondMembers[1], long.MaxValue, 10).ConfigureAwait(true)).Messages);
        Assert.Equal((RemovedFileKind.None, body, fileName, contentType), (kept.RemovedFile, kept.Body, kept.AttachmentFileName, kept.AttachmentContentType));
        Assert.Equal(secondMessage, kept.Id.Value);
        Assert.NotEmpty(await search.SearchRoomMessagesAsync(second, secondRoom, secondMembers[1], "gia", null, null, null, 10).ConfigureAwait(true));

        // Words a member wrote beside the file are still found after it is gone.
        await _db.ExecAdminAsync($"UPDATE message SET body = 'ghi chú giả' WHERE id = '{firstMessage}'").ConfigureAwait(true);
        Assert.NotEmpty(await search.SearchRoomMessagesAsync(first, firstRoom, firstMembers[1], "ghi chu", null, null, null, 10).ConfigureAwait(true));
        Assert.NotEmpty(await search.SearchMessagesAllRoomsAsync(first, firstMembers[1], "ghi chu", null, null, null, 10).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, List<MemberId> Members, RoomId Room, Guid Message)> SendAsync(
        string slug, string fileName, string contentType, string body)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 2).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(false);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], body)).ConfigureAwait(false);
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{objectId}', '{members[0].Value}', '{room.Value}', 4, 'k/{objectId}', '{fileName}', '{contentType}', 10, 2, now(), now());
            UPDATE message SET attachment_object_id = '{objectId}', attachment_file_name = '{fileName}', attachment_content_type = '{contentType}',
                   attachment_size_bytes = 10, attachment_count = 1
            WHERE id = '{sent.Message!.Id.Value}';
            """).ConfigureAwait(false);
        return (organization, members, room, sent.Message.Id.Value);
    }
}
