// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>Outcome of a successful export build.</summary>
public readonly record struct DataSubjectExportResult(long MessageCount, long SizeBytes);

/// <summary>Raised when the generated export would exceed the configured cap; no partial export is ever delivered.</summary>
public sealed class DataSubjectExportTooLargeException : Exception
{
    /// <summary>Initializes a new <see cref="DataSubjectExportTooLargeException"/>.</summary>
    public DataSubjectExportTooLargeException()
        : base("The data-subject export exceeds the configured size cap.")
    {
    }
}

/// <summary>
/// Builds <c>member-export-&lt;requestId&gt;.zip</c>: JSON files (manifest, profile, memberships, messages, attachment metadata,
/// audit events, privacy acknowledgements, sessions, personal quick replies, answered customer waits, reply counts, poll votes, created polls, board items, friend requests, poll actions, conversation labels, reactions). Never writes the password hash, token hashes or file bytes.
/// </summary>
public sealed class DataSubjectExportBuilder
{
    // Said in every export, so that a missing vote is not read as "did not vote".
    private const string AnonymousVotesNote =
        "Votes in anonymous polls are not included, because an administrator downloads this file.";

    // Said in every export, so that the file is not read as everything the member ever wrote.
    private const string LeftOutNote =
        "Internal notes and replies to customers are not included, because they can hold data of customers and an administrator downloads this file. "
        + "Names and topics of rooms, and which conversations carry which private label, are not included either. "
        + "The server keeps a secret part of the key of the data on the member's devices once a device has asked for it; the value is not included. "
        + "An employment record about the member, with files such as copies of papers, may exist and is not included either; the employer shows it on request.";

    /// <summary>Maximum message objects per <c>messages-NNNN.json</c> file.</summary>
    public const int MessagesPerFile = 5000;

    private const int ReadBatch = 2000;

    private const int FlushThreshold = 64 * 1024;

    private readonly IDataSubjectExportReader _reader;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="DataSubjectExportBuilder"/>.</summary>
    public DataSubjectExportBuilder(IDataSubjectExportReader reader, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _reader = reader;
        _timeProvider = timeProvider;
    }

    /// <summary>Writes the export zip for <paramref name="request"/> into <paramref name="destination"/> (seekable, left open).</summary>
    /// <exception cref="DataSubjectExportTooLargeException">The archive exceeded <paramref name="maxBytes"/>.</exception>
    public async Task<DataSubjectExportResult> BuildAsync(DataSubjectRequest request, Stream destination, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(destination);
        if (request.Kind == DataSubjectRequestKind.GroupSenderExport)
        {
            return await new GroupSenderExportWriter(_reader, _timeProvider).WriteAsync(request, destination, maxBytes, ct).ConfigureAwait(false);
        }

        if (request.Kind == DataSubjectRequestKind.ContactExport)
        {
            return await new ContactExportWriter(_reader, _timeProvider).WriteAsync(request, destination, maxBytes, ct).ConfigureAwait(false);
        }

        if (request.SubjectMemberId is not { } member)
        {
            throw new ArgumentException("An export request needs a subject member.", nameof(request));
        }

        Nx.Domain.Identifiers.OrganizationId organization = request.OrganizationId;
        long messageCount = 0;
        int messageFiles = 0;

        ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
        await using (zip.ConfigureAwait(false))
        {
            DataSubjectExportProfile? profile = await _reader.GetExportProfileAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "profile.json", w => WriteProfile(w, profile), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportMembership> memberships = await _reader.ListExportMembershipsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "memberships.json", w => WriteMemberships(w, memberships), ct).ConfigureAwait(false);

            // Messages: keyset paging, files of at most MessagesPerFile objects.
            DateTimeOffset afterCreatedAt = DateTimeOffset.MinValue;
            Guid afterId = Guid.Empty;
            ZipArchiveEntry? entry = null;
            Stream? entryStream = null;
            Utf8JsonWriter? writer = null;
            int inFile = 0;
            try
            {
                while (true)
                {
                    IReadOnlyList<DataSubjectExportMessage> batch = await _reader
                        .ListExportMessagesAsync(organization, member, afterCreatedAt, afterId, ReadBatch, ct)
                        .ConfigureAwait(false);
                    for (int i = 0; i < batch.Count; i++)
                    {
                        if (writer is null)
                        {
                            messageFiles++;
                            entry = zip.CreateEntry(string.Create(CultureInfo.InvariantCulture, $"messages-{messageFiles:D4}.json"), CompressionLevel.Optimal);
                            entryStream = await entry.OpenAsync(ct).ConfigureAwait(false);
#pragma warning disable CA2000 // Disposed by CloseArrayAsync, or by the finally block when the loop faults.
                            writer = new Utf8JsonWriter(entryStream);
#pragma warning restore CA2000
                            writer.WriteStartArray();
                            inFile = 0;
                        }

                        WriteMessage(writer, batch[i]);
                        inFile++;
                        messageCount++;
                        if (inFile >= MessagesPerFile)
                        {
                            await CloseArrayAsync(writer, entryStream!).ConfigureAwait(false);
                            writer = null;
                            entryStream = null;
                            this.CheckSize(destination, maxBytes);
                        }
                    }

                    if (batch.Count < ReadBatch)
                    {
                        break;
                    }

                    afterCreatedAt = batch[^1].CreatedAt;
                    afterId = batch[^1].MessageId;
                    ct.ThrowIfCancellationRequested();
                }

                if (writer is not null)
                {
                    await CloseArrayAsync(writer, entryStream!).ConfigureAwait(false);
                    writer = null;
                    entryStream = null;
                    this.CheckSize(destination, maxBytes);
                }
            }
            finally
            {
                if (writer is not null)
                {
                    await writer.DisposeAsync().ConfigureAwait(false);
                }

                if (entryStream is not null)
                {
                    await entryStream.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (messageFiles == 0)
            {
                messageFiles = 1;
                await WriteEntryAsync(zip, "messages-0001.json", static w => { w.WriteStartArray(); w.WriteEndArray(); }, ct).ConfigureAwait(false);
            }

            IReadOnlyList<DataSubjectExportAttachment> attachments = await _reader.ListExportAttachmentsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "attachments.json", w => WriteAttachments(w, attachments), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportAuditEvent> audit = await _reader.ListExportAuditEventsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "audit-events.json", w => WriteAudit(w, audit, member.Value), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportAck> acks = await _reader.ListExportAcknowledgementsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "privacy-acknowledgements.json", w => WriteAcks(w, acks), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportSession> sessions = await _reader.ListExportSessionsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "sessions.json", w => WriteSessions(w, sessions), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportQuickReply> quickReplies = await _reader.ListExportQuickRepliesAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "quick-replies.json", w => WriteQuickReplies(w, quickReplies), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportDealPipeline> pipelines = await _reader.ListExportDealPipelinesAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "deal-pipelines.json", w => WriteDealPipelines(w, pipelines), ct).ConfigureAwait(false);

            IReadOnlyList<DataSubjectExportAnsweredWait> waits = await _reader.ListExportAnsweredWaitsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "answered-waits.json", w => WriteAnsweredWaits(w, waits), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportReplyCount> replyCounts = await _reader.ListExportReplyCountsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "reply-counts.json", w => WriteReplyCounts(w, replyCounts), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportAnnouncement> announcements = await _reader.ListExportAnnouncementsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "announcements.json", w => WriteAnnouncements(w, announcements), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportAnnouncementReceipt> receipts = await _reader.ListExportAnnouncementReceiptsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "announcement-confirmations.json", w => WriteAnnouncementReceipts(w, receipts), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportPollVote> pollVotes = await _reader.ListExportPollVotesAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "poll-votes.json", w => WritePollVotes(w, pollVotes), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportPoll> polls = await _reader.ListExportPollsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "polls.json", w => WritePolls(w, polls), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportBoardItem> boardItems = await _reader.ListExportBoardItemsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "board-items.json", w => WriteBoardItems(w, boardItems), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportFriendRequest> friendRequests = await _reader.ListExportFriendRequestsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "friend-requests.json", w => WriteFriendRequests(w, friendRequests), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportPollAction> pollActions = await _reader.ListExportPollActionsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "channel-poll-actions.json", w => WritePollActions(w, pollActions), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportConversationLabel> labels = await _reader.ListExportConversationLabelsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "conversation-labels.json", w => WriteConversationLabels(w, labels), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            IReadOnlyList<DataSubjectExportReaction> reactions = await _reader.ListExportReactionsAsync(organization, member, ct).ConfigureAwait(false);
            await WriteEntryAsync(zip, "reactions.json", w => WriteReactions(w, reactions), ct).ConfigureAwait(false);
            this.CheckSize(destination, maxBytes);

            DateTimeOffset generatedAt = _timeProvider.GetUtcNow();
            int fileCount = messageFiles;
            long totalMessages = messageCount;
            await WriteEntryAsync(
                zip,
                "manifest.json",
                w =>
                {
                    w.WriteStartObject();
                    w.WriteNumber("schemaVersion", 1);
                    w.WriteString("requestId", request.Id.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("memberId", member.Value.ToString("N", CultureInfo.InvariantCulture));
                    w.WriteString("generatedAt", Iso(generatedAt));
                    w.WriteString("note", LeftOutNote);
                    w.WriteStartObject("sections");
                    WriteSection(w, "profile", profile is null ? 0 : 1, null);
                    WriteSection(w, "memberships", memberships.Count, null);
                    WriteSection(w, "messages", totalMessages, fileCount);
                    WriteSection(w, "attachments", attachments.Count, null);
                    WriteSection(w, "auditEvents", audit.Count, null);
                    WriteSection(w, "privacyAcknowledgements", acks.Count, null);
                    WriteSection(w, "sessions", sessions.Count, null);
                    WriteSection(w, "quickReplies", quickReplies.Count, null);
                    WriteSection(w, "dealPipelines", pipelines.Count, null);
                    WriteSection(w, "answeredWaits", waits.Count, null);
                    WriteSection(w, "replyCounts", replyCounts.Count, null);
                    WriteSection(w, "announcements", announcements.Count, null);
                    WriteSection(w, "announcementConfirmations", receipts.Count, null);
                    WriteSection(w, "pollVotes", pollVotes.Count, null, AnonymousVotesNote);
                    WriteSection(w, "polls", polls.Count, null);
                    WriteSection(w, "boardItems", boardItems.Count, null);
                    WriteSection(w, "friendRequests", friendRequests.Count, null);
                    WriteSection(w, "channelPollActions", pollActions.Count, null);
                    WriteSection(w, "conversationLabels", labels.Count, null);
                    WriteSection(w, "reactions", reactions.Count, null);
                    w.WriteEndObject();
                    w.WriteEndObject();
                },
                ct).ConfigureAwait(false);
        }

        this.CheckSize(destination, maxBytes);
        return new DataSubjectExportResult(messageCount, destination.Length);
    }

    private static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    private void CheckSize(Stream destination, long maxBytes)
    {
        if (destination.CanSeek && destination.Length > maxBytes)
        {
            throw new DataSubjectExportTooLargeException();
        }
    }

    private static async Task CloseArrayAsync(Utf8JsonWriter writer, Stream entryStream)
    {
        writer.WriteEndArray();
        await writer.FlushAsync().ConfigureAwait(false);
        await writer.DisposeAsync().ConfigureAwait(false);
        await entryStream.DisposeAsync().ConfigureAwait(false);
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, Action<Utf8JsonWriter> write, CancellationToken ct)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        Stream stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            Utf8JsonWriter writer = new(stream);
            await using (writer.ConfigureAwait(false))
            {
                write(writer);
                await writer.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static void WriteSection(Utf8JsonWriter w, string name, long count, int? files, string? note = null)
    {
        w.WriteStartObject(name);
        w.WriteNumber("count", count);
        if (files is { } f)
        {
            w.WriteNumber("files", f);
        }

        w.WriteBoolean("complete", true);
        if (note is not null)
        {
            w.WriteString("note", note);
        }

        w.WriteEndObject();
    }

    private static void WriteNullableGuid(Utf8JsonWriter w, string name, Guid? value)
    {
        if (value is { } g)
        {
            w.WriteString(name, g);
        }
        else
        {
            w.WriteNull(name);
        }
    }

    private static void WriteNullableDate(Utf8JsonWriter w, string name, DateTimeOffset? value)
    {
        if (value is { } d)
        {
            w.WriteString(name, Iso(d));
        }
        else
        {
            w.WriteNull(name);
        }
    }

    private static void WriteProfile(Utf8JsonWriter w, DataSubjectExportProfile? p)
    {
        w.WriteStartObject();
        if (p is not null)
        {
            w.WriteString("memberId", p.MemberId);
            w.WriteString("displayName", p.DisplayName);
            w.WriteString("email", p.Email);
            w.WriteString("phoneNumber", p.PhoneNumber);
            w.WriteString("bio", p.Bio);
            w.WriteNumber("gender", p.Gender);
            w.WriteNumber("birthDay", p.BirthDay);
            w.WriteNumber("birthMonth", p.BirthMonth);
            w.WriteNumber("birthYear", p.BirthYear);
            w.WriteNumber("status", p.Status);
            w.WriteStartArray("roles");
            for (int i = 0; i < p.RoleSlugs.Count; i++)
            {
                w.WriteStringValue(p.RoleSlugs[i]);
            }

            w.WriteEndArray();
            w.WriteString("createdAt", Iso(p.CreatedAt));
            WriteNullableDate(w, "lastSeenAt", p.LastSeenAt);
            WriteNullableGuid(w, "avatarObjectId", p.AvatarObjectId);
            WriteNullableGuid(w, "coverObjectId", p.CoverObjectId);
            WriteNullableDate(w, "erasedAt", p.ErasedAt);
        }

        w.WriteEndObject();
    }

    // The writer holds what it has not flushed, so a long list is handed to the archive as it grows and not built whole.
    private static void EndRow(Utf8JsonWriter w)
    {
        w.WriteEndObject();
        if (w.BytesPending >= FlushThreshold)
        {
            w.Flush();
        }
    }

    private static void WriteMemberships(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportMembership> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportMembership r = rows[i];
            w.WriteStartObject();
            w.WriteString("roomId", r.RoomId);
            w.WriteNumber("roomKind", r.RoomKind);
            w.WriteNumber("memberRole", r.Role);
            w.WriteString("joinedAt", Iso(r.JoinedAt));
            w.WriteNumber("lastReadSeq", r.LastReadSeq);
            w.WriteNumber("clearedBeforeSeq", r.ClearedBeforeSeq);
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteMessage(Utf8JsonWriter w, DataSubjectExportMessage m)
    {
        w.WriteStartObject();
        w.WriteString("messageId", m.MessageId);
        w.WriteString("roomId", m.RoomId);
        w.WriteNumber("roomSeq", m.RoomSeq);
        w.WriteString("createdAt", Iso(m.CreatedAt));
        WriteNullableDate(w, "editedAt", m.EditedAt);
        WriteNullableDate(w, "recalledAt", m.RecalledAt);
        w.WriteNumber("kind", m.Kind);
        WriteNullableGuid(w, "replyToMessageId", m.ReplyToMessageId);
        w.WriteString("body", m.Body);
        WriteNullableGuid(w, "attachmentObjectId", m.AttachmentObjectId);
        WriteNullableDate(w, "attachmentRemovedByAdministratorAt", m.AttachmentRemovedAt);
        EndRow(w);
    }

    private static void WriteAttachments(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAttachment> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportAttachment r = rows[i];
            w.WriteStartObject();
            w.WriteString("objectId", r.ObjectId);
            w.WriteNumber("purpose", r.Purpose);
            w.WriteString("fileName", r.FileName);
            w.WriteString("contentType", r.ContentType);
            w.WriteNumber("sizeBytes", r.SizeBytes);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            WriteNullableDate(w, "committedAt", r.CommittedAt);
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteAudit(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAuditEvent> rows, Guid memberId)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportAuditEvent r = rows[i];
            // Rows about a staff record keep what was done and when: record id, file id and kind belong to the employer.
            bool staffRecord = r.TargetKind == (short)AuditTargetKind.StaffRecord;
            // Rows of the file library keep what was done, when and by whom. The filter and whose files were seen are for
            // the file library right alone; the member's own name stays where the row is about them.
            bool library = r.Action is >= (short)AuditAction.FileListViewed and <= (short)AuditAction.FileFiguresViewed;
            Guid? targetMember = library && r.TargetMemberId != memberId ? null : r.TargetMemberId;
            w.WriteStartObject();
            w.WriteString("id", r.Id);
            w.WriteNumber("action", r.Action);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteNumber("targetKind", r.TargetKind);
            WriteNullableGuid(w, "targetId", staffRecord || (library && r.TargetId != memberId) ? null : r.TargetId);
            WriteNullableGuid(w, "actorMemberId", r.ActorMemberId);
            WriteNullableGuid(w, "targetMemberId", targetMember);
            w.WriteString("detailJson", staffRecord || library ? null : r.DetailJson);
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteAcks(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAck> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteNumber("noticeVersion", rows[i].NoticeVersion);
            w.WriteString("acknowledgedAt", Iso(rows[i].AcknowledgedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WritePollVotes(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportPollVote> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportPollVote vote = rows[i];
            w.WriteStartObject();
            w.WriteString("roomId", vote.RoomId);
            w.WriteString("messageId", vote.MessageId);
            WriteStrings(w, "chosenOptions", vote.ChosenOptions);
            w.WriteString("votedAt", Iso(vote.VotedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WritePolls(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportPoll> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("roomId", rows[i].RoomId);
            w.WriteString("messageId", rows[i].MessageId);
            WriteStrings(w, "options", rows[i].Options);
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteBoardItems(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportBoardItem> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportBoardItem r = rows[i];
            w.WriteStartObject();
            w.WriteString("boardItemId", r.ItemId);
            w.WriteString("roomId", r.RoomId);
            w.WriteNumber("kind", r.Kind);
            w.WriteString("title", r.Title);
            w.WriteString("content", r.Content);
            WriteNullableDate(w, "dueAt", r.DueAt);
            w.WriteBoolean("pinned", r.IsPinned);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteString("updatedAt", Iso(r.UpdatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteFriendRequests(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportFriendRequest> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportFriendRequest r = rows[i];
            w.WriteStartObject();
            w.WriteString("friendRequestId", r.RequestId);
            w.WriteString("otherMemberId", r.OtherMemberId);
            w.WriteString("direction", r.Sent ? "sent" : "received");
            if (r.Sent)
            {
                w.WriteString("greeting", r.Greeting);
                w.WriteString("source", r.Source);
            }

            w.WriteNumber("status", r.Status);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteString("updatedAt", Iso(r.UpdatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WritePollActions(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportPollAction> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportPollAction r = rows[i];
            w.WriteStartObject();
            w.WriteNumber("kind", r.Kind);
            w.WriteNumber("status", r.Status);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteConversationLabels(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportConversationLabel> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportConversationLabel r = rows[i];
            w.WriteStartObject();
            w.WriteString("labelId", r.LabelId);
            w.WriteString("name", r.Name);
            w.WriteNumber("colorIndex", r.ColorIndex);
            w.WriteNumber("sortOrder", r.SortOrder);
            w.WriteString("updatedAt", Iso(r.UpdatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteReactions(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportReaction> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("roomId", rows[i].RoomId);
            w.WriteString("messageId", rows[i].MessageId);
            w.WriteString("emoji", rows[i].Emoji);
            w.WriteString("reactedAt", Iso(rows[i].CreatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        for (int i = 0; i < values.Count; i++)
        {
            w.WriteStringValue(values[i]);
        }

        w.WriteEndArray();
    }

    private static void WriteQuickReplies(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportQuickReply> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportQuickReply r = rows[i];
            w.WriteStartObject();
            w.WriteString("quickReplyId", r.Id);
            w.WriteString("shortcut", r.Shortcut);
            w.WriteString("title", r.Title);
            w.WriteString("body", r.Body);
            w.WriteStartArray("attachmentObjectIds");
            for (int j = 0; j < r.AttachmentObjectIds.Count; j++)
            {
                w.WriteStringValue(r.AttachmentObjectIds[j]);
            }

            w.WriteEndArray();
            w.WriteBoolean("sendImmediately", r.SendImmediately);
            w.WriteNumber("sortOrder", r.SortOrder);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteString("updatedAt", Iso(r.UpdatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteDealPipelines(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportDealPipeline> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportDealPipeline r = rows[i];
            w.WriteStartObject();
            w.WriteString("pipelineId", r.Id);
            w.WriteString("name", r.Name);
            w.WriteBoolean("archived", r.Archived);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteString("updatedAt", Iso(r.UpdatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteAnsweredWaits(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAnsweredWait> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("conversationId", rows[i].ConversationId);
            w.WriteString("startedAt", Iso(rows[i].StartedAt));
            w.WriteString("endedAt", Iso(rows[i].EndedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteReplyCounts(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportReplyCount> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("quarterHourStart", Iso(rows[i].QuarterHourStart));
            w.WriteString("channelAccountId", rows[i].ChannelAccountId);
            w.WriteNumber("replies", rows[i].Replies);
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteAnnouncements(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAnnouncement> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportAnnouncement r = rows[i];
            w.WriteStartObject();
            w.WriteString("announcementId", r.Id);
            w.WriteString("title", r.Title);
            w.WriteString("body", r.Body);
            w.WriteNumber("level", r.Level);
            w.WriteString("startsAt", Iso(r.StartsAt));
            w.WriteString("endsAt", Iso(r.EndsAt));
            WriteNullableDate(w, "withdrawnAt", r.WithdrawnAt);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteAnnouncementReceipts(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportAnnouncementReceipt> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("announcementId", rows[i].AnnouncementId);
            w.WriteString("confirmedAt", Iso(rows[i].CreatedAt));
            EndRow(w);
        }

        w.WriteEndArray();
    }

    private static void WriteSessions(Utf8JsonWriter w, IReadOnlyList<DataSubjectExportSession> rows)
    {
        w.WriteStartArray();
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectExportSession r = rows[i];
            w.WriteStartObject();
            w.WriteString("sessionId", r.Id);
            w.WriteString("deviceName", r.DeviceName);
            w.WriteString("createdAt", Iso(r.CreatedAt));
            w.WriteString("lastSeenAt", Iso(r.LastSeenAt));
            WriteNullableDate(w, "revokedAt", r.RevokedAt);
            if (r.RevokeReason is { } reason)
            {
                w.WriteNumber("revokeReason", reason);
            }
            else
            {
                w.WriteNull("revokeReason");
            }

            EndRow(w);
        }

        w.WriteEndArray();
    }
}
