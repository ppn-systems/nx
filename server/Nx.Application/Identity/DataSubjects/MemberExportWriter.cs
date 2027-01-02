// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using static Nx.Application.Identity.DataSubjects.ExportArchive;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Writes <c>member-export-&lt;requestId&gt;.zip</c>: JSON files (manifest, profile, memberships, messages, attachment metadata,
/// audit events, privacy acknowledgements, sessions, personal quick replies, answered customer waits, reply counts, poll votes, created polls, board items, friend requests, poll actions, conversation labels, reactions, contacts, room invitations, devices, organization units, pipeline memberships, mentions, hidden messages, read positions in customer conversations, agent availability and places). Never writes the password hash, token hashes, push tokens or file bytes.
/// </summary>
internal sealed class MemberExportWriter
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

    private readonly IDataSubjectExportReader _reader;
    private readonly TimeProvider _timeProvider;

    internal MemberExportWriter(IDataSubjectExportReader reader, TimeProvider timeProvider)
    {
        _reader = reader;
        _timeProvider = timeProvider;
    }

    internal async Task<DataSubjectExportResult> WriteAsync(DataSubjectRequest request, Stream destination, long maxBytes, CancellationToken ct)
    {
        if (request.SubjectMemberId is not { } member)
        {
            throw new ArgumentException("An export request needs a subject member.", nameof(request));
        }

        OrganizationId organization = request.OrganizationId;
        long messageCount;
        ExportArchive archive = new(destination, maxBytes);
        await using (archive.ConfigureAwait(false))
        {
            DataSubjectExportProfile? profile = await _reader.GetExportProfileAsync(organization, member, ct).ConfigureAwait(false);
            await archive.WriteObjectAsync("profile.json", "profile", profile is null ? 0 : 1, w => WriteProfile(w, profile), ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "memberships.json",
                "memberships",
                await _reader.ListExportMembershipsAsync(organization, member, ct).ConfigureAwait(false),
                WriteMembership,
                null,
                ct).ConfigureAwait(false);

            messageCount = await archive.WriteMessageFilesAsync(
                "messages",
                (CreatedAt: DateTimeOffset.MinValue, Id: Guid.Empty),
                after => _reader.ListExportMessagesAsync(organization, member, after.CreatedAt, after.Id, ReadBatch, ct),
                static m => (m.CreatedAt, m.MessageId),
                WriteMessage,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "attachments.json",
                "attachments",
                await _reader.ListExportAttachmentsAsync(organization, member, ct).ConfigureAwait(false),
                WriteAttachment,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "audit-events.json",
                "auditEvents",
                await _reader.ListExportAuditEventsAsync(organization, member, ct).ConfigureAwait(false),
                (w, r) => WriteAuditEvent(w, r, member.Value),
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "privacy-acknowledgements.json",
                "privacyAcknowledgements",
                await _reader.ListExportAcknowledgementsAsync(organization, member, ct).ConfigureAwait(false),
                WriteAck,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "sessions.json",
                "sessions",
                await _reader.ListExportSessionsAsync(organization, member, ct).ConfigureAwait(false),
                WriteSession,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "quick-replies.json",
                "quickReplies",
                await _reader.ListExportQuickRepliesAsync(organization, member, ct).ConfigureAwait(false),
                WriteQuickReply,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "deal-pipelines.json",
                "dealPipelines",
                await _reader.ListExportDealPipelinesAsync(organization, member, ct).ConfigureAwait(false),
                WriteDealPipeline,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "answered-waits.json",
                "answeredWaits",
                await _reader.ListExportAnsweredWaitsAsync(organization, member, ct).ConfigureAwait(false),
                WriteAnsweredWait,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "reply-counts.json",
                "replyCounts",
                await _reader.ListExportReplyCountsAsync(organization, member, ct).ConfigureAwait(false),
                WriteReplyCount,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "announcements.json",
                "announcements",
                await _reader.ListExportAnnouncementsAsync(organization, member, ct).ConfigureAwait(false),
                WriteAnnouncement,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "announcement-confirmations.json",
                "announcementConfirmations",
                await _reader.ListExportAnnouncementReceiptsAsync(organization, member, ct).ConfigureAwait(false),
                WriteAnnouncementReceipt,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "poll-votes.json",
                "pollVotes",
                await _reader.ListExportPollVotesAsync(organization, member, ct).ConfigureAwait(false),
                WritePollVote,
                AnonymousVotesNote,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "polls.json",
                "polls",
                await _reader.ListExportPollsAsync(organization, member, ct).ConfigureAwait(false),
                WritePoll,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "board-items.json",
                "boardItems",
                await _reader.ListExportBoardItemsAsync(organization, member, ct).ConfigureAwait(false),
                WriteBoardItem,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "friend-requests.json",
                "friendRequests",
                await _reader.ListExportFriendRequestsAsync(organization, member, ct).ConfigureAwait(false),
                WriteFriendRequest,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "channel-poll-actions.json",
                "channelPollActions",
                await _reader.ListExportPollActionsAsync(organization, member, ct).ConfigureAwait(false),
                WritePollAction,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "conversation-labels.json",
                "conversationLabels",
                await _reader.ListExportConversationLabelsAsync(organization, member, ct).ConfigureAwait(false),
                WriteConversationLabel,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "reactions.json",
                "reactions",
                await _reader.ListExportReactionsAsync(organization, member, ct).ConfigureAwait(false),
                WriteReaction,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "contacts.json",
                "contacts",
                await _reader.ListExportFriendshipsAsync(organization, member, ct).ConfigureAwait(false),
                WriteFriendship,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "room-invitations.json",
                "roomInvitations",
                await _reader.ListExportRoomInvitationsAsync(organization, member, ct).ConfigureAwait(false),
                WriteRoomInvitation,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "devices.json",
                "devices",
                await _reader.ListExportDevicesAsync(organization, member, ct).ConfigureAwait(false),
                WriteDevice,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "organization-units.json",
                "organizationUnits",
                await _reader.ListExportOrganizationUnitsAsync(organization, member, ct).ConfigureAwait(false),
                WriteOrganizationUnit,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "deal-pipeline-memberships.json",
                "dealPipelineMemberships",
                await _reader.ListExportPipelineMembershipsAsync(organization, member, ct).ConfigureAwait(false),
                WritePipelineMembership,
                null,
                ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "mentions.json",
                "mentions",
                (CreatedAt: DateTimeOffset.MinValue, Room: Guid.Empty, Seq: 0L),
                after => _reader.ListExportMentionsAsync(organization, member, after.CreatedAt, after.Room, after.Seq, ReadBatch, ct),
                static m => (m.CreatedAt, m.RoomId, m.Seq),
                include: null,
                WriteMention,
                ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "hidden-messages.json",
                "hiddenMessages",
                Guid.Empty,
                after => _reader.ListExportHiddenMessagesAsync(organization, member, after, ReadBatch, ct),
                static h => h.MessageId,
                include: null,
                WriteHiddenMessage,
                ct).ConfigureAwait(false);

            await archive.WritePagedAsync(
                "conversation-reads.json",
                "conversationReads",
                Guid.Empty,
                after => _reader.ListExportConversationReadsAsync(organization, member, after, ReadBatch, ct),
                static c => c.ConversationId,
                include: null,
                WriteConversationRead,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "agent-availability.json",
                "agentAvailability",
                await _reader.ListExportAgentAvailabilityAsync(organization, member, ct).ConfigureAwait(false),
                WriteAgentAvailability,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteListAsync(
                "agent-places.json",
                "agentPlaces",
                await _reader.ListExportAgentPlacesAsync(organization, member, ct).ConfigureAwait(false),
                WriteAgentPlace,
                null,
                ct).ConfigureAwait(false);

            await archive.WriteManifestAsync(
                request.Id,
                w => w.WriteString("memberId", member.Value.ToString("N", CultureInfo.InvariantCulture)),
                _timeProvider.GetUtcNow(),
                LeftOutNote,
                ct).ConfigureAwait(false);
        }

        CheckSize(destination, maxBytes);
        return new DataSubjectExportResult(messageCount, destination.Length);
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

    private static void WriteMembership(Utf8JsonWriter w, DataSubjectExportMembership r)
    {
        w.WriteStartObject();
        w.WriteString("roomId", r.RoomId);
        w.WriteNumber("roomKind", r.RoomKind);
        w.WriteNumber("memberRole", r.Role);
        w.WriteString("joinedAt", Iso(r.JoinedAt));
        w.WriteNumber("lastReadSeq", r.LastReadSeq);
        w.WriteNumber("clearedBeforeSeq", r.ClearedBeforeSeq);
        w.WriteEndObject();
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
        w.WriteEndObject();
    }

    private static void WriteAttachment(Utf8JsonWriter w, DataSubjectExportAttachment r)
    {
        w.WriteStartObject();
        w.WriteString("objectId", r.ObjectId);
        w.WriteNumber("purpose", r.Purpose);
        w.WriteString("fileName", r.FileName);
        w.WriteString("contentType", r.ContentType);
        w.WriteNumber("sizeBytes", r.SizeBytes);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        WriteNullableDate(w, "committedAt", r.CommittedAt);
        w.WriteEndObject();
    }

    private static void WriteAuditEvent(Utf8JsonWriter w, DataSubjectExportAuditEvent r, Guid memberId)
    {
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
        w.WriteEndObject();
    }

    private static void WriteAck(Utf8JsonWriter w, DataSubjectExportAck r)
    {
        w.WriteStartObject();
        w.WriteNumber("noticeVersion", r.NoticeVersion);
        w.WriteString("acknowledgedAt", Iso(r.AcknowledgedAt));
        w.WriteEndObject();
    }

    private static void WritePollVote(Utf8JsonWriter w, DataSubjectExportPollVote vote)
    {
        w.WriteStartObject();
        w.WriteString("roomId", vote.RoomId);
        w.WriteString("messageId", vote.MessageId);
        WriteStrings(w, "chosenOptions", vote.ChosenOptions);
        w.WriteString("votedAt", Iso(vote.VotedAt));
        w.WriteEndObject();
    }

    private static void WritePoll(Utf8JsonWriter w, DataSubjectExportPoll r)
    {
        w.WriteStartObject();
        w.WriteString("roomId", r.RoomId);
        w.WriteString("messageId", r.MessageId);
        WriteStrings(w, "options", r.Options);
        w.WriteEndObject();
    }

    private static void WriteBoardItem(Utf8JsonWriter w, DataSubjectExportBoardItem r)
    {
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
        w.WriteEndObject();
    }

    private static void WriteFriendRequest(Utf8JsonWriter w, DataSubjectExportFriendRequest r)
    {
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
        w.WriteEndObject();
    }

    private static void WritePollAction(Utf8JsonWriter w, DataSubjectExportPollAction r)
    {
        w.WriteStartObject();
        w.WriteNumber("kind", r.Kind);
        w.WriteNumber("status", r.Status);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteConversationLabel(Utf8JsonWriter w, DataSubjectExportConversationLabel r)
    {
        w.WriteStartObject();
        w.WriteString("labelId", r.LabelId);
        w.WriteString("name", r.Name);
        w.WriteNumber("colorIndex", r.ColorIndex);
        w.WriteNumber("sortOrder", r.SortOrder);
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteReaction(Utf8JsonWriter w, DataSubjectExportReaction r)
    {
        w.WriteStartObject();
        w.WriteString("roomId", r.RoomId);
        w.WriteString("messageId", r.MessageId);
        w.WriteString("emoji", r.Emoji);
        w.WriteString("reactedAt", Iso(r.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteFriendship(Utf8JsonWriter w, DataSubjectExportFriendship r)
    {
        w.WriteStartObject();
        w.WriteString("otherMemberId", r.OtherMemberId);
        w.WriteString("since", Iso(r.Since));
        w.WriteEndObject();
    }

    private static void WriteRoomInvitation(Utf8JsonWriter w, DataSubjectExportRoomInvitation r)
    {
        w.WriteStartObject();
        w.WriteString("invitationId", r.InvitationId);
        w.WriteString("roomId", r.RoomId);
        w.WriteString("otherMemberId", r.OtherMemberId);
        w.WriteString("direction", r.Sent ? "sent" : "received");
        w.WriteNumber("status", r.Status);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteDevice(Utf8JsonWriter w, DataSubjectExportDevice r)
    {
        w.WriteStartObject();
        w.WriteNumber("platform", r.Platform);
        w.WriteString("language", r.Locale);
        w.WriteString("registeredAt", Iso(r.CreatedAt));
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        WriteNullableDate(w, "endedAt", r.InvalidatedAt);
        w.WriteEndObject();
    }

    private static void WriteOrganizationUnit(Utf8JsonWriter w, DataSubjectExportOrganizationUnit r)
    {
        w.WriteStartObject();
        w.WriteString("unitId", r.UnitId);
        w.WriteString("name", r.Name);
        w.WriteString("assignedAt", Iso(r.AssignedAt));
        w.WriteEndObject();
    }

    private static void WritePipelineMembership(Utf8JsonWriter w, DataSubjectExportPipelineMembership r)
    {
        w.WriteStartObject();
        w.WriteString("pipelineId", r.PipelineId);
        w.WriteString("name", r.Name);
        w.WriteBoolean("archived", r.Archived);
        w.WriteEndObject();
    }

    private static void WriteMention(Utf8JsonWriter w, DataSubjectExportMention r)
    {
        w.WriteStartObject();
        w.WriteString("roomId", r.RoomId);
        w.WriteNumber("roomSeq", r.Seq);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteHiddenMessage(Utf8JsonWriter w, DataSubjectExportHiddenMessage r)
    {
        w.WriteStartObject();
        w.WriteString("roomId", r.RoomId);
        w.WriteNumber("roomSeq", r.Seq);
        w.WriteString("hiddenAt", Iso(r.HiddenAt));
        w.WriteEndObject();
    }

    private static void WriteConversationRead(Utf8JsonWriter w, DataSubjectExportConversationRead r)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", r.ConversationId);
        w.WriteNumber("lastReadSeq", r.LastReadSeq);
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteAgentAvailability(Utf8JsonWriter w, DataSubjectExportAgentAvailability r)
    {
        w.WriteStartObject();
        w.WriteNumber("availability", r.Availability);
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteAgentPlace(Utf8JsonWriter w, DataSubjectExportAgentPlace r)
    {
        w.WriteStartObject();
        w.WriteString("channelAccountId", r.ChannelAccountId);
        WriteNullableNumber(w, "weight", r.Weight);
        WriteNullableNumber(w, "sortOrder", r.SortOrder);
        WriteNullableDate(w, "lastAssignedAt", r.LastAssignedAt);
        WriteNullableNumber(w, "cyclePosition", r.CyclePosition);
        WriteNullableNumber(w, "cycleRemaining", r.CycleRemaining);
        w.WriteEndObject();
    }

    private static void WriteNullableNumber(Utf8JsonWriter w, string name, int? value)
    {
        if (value is { } number)
        {
            w.WriteNumber(name, number);
        }
        else
        {
            w.WriteNull(name);
        }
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

    private static void WriteQuickReply(Utf8JsonWriter w, DataSubjectExportQuickReply r)
    {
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
        w.WriteEndObject();
    }

    private static void WriteDealPipeline(Utf8JsonWriter w, DataSubjectExportDealPipeline r)
    {
        w.WriteStartObject();
        w.WriteString("pipelineId", r.Id);
        w.WriteString("name", r.Name);
        w.WriteBoolean("archived", r.Archived);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        w.WriteString("updatedAt", Iso(r.UpdatedAt));
        w.WriteEndObject();
    }

    private static void WriteAnsweredWait(Utf8JsonWriter w, DataSubjectExportAnsweredWait r)
    {
        w.WriteStartObject();
        w.WriteString("conversationId", r.ConversationId);
        w.WriteString("startedAt", Iso(r.StartedAt));
        w.WriteString("endedAt", Iso(r.EndedAt));
        w.WriteEndObject();
    }

    private static void WriteReplyCount(Utf8JsonWriter w, DataSubjectExportReplyCount r)
    {
        w.WriteStartObject();
        w.WriteString("quarterHourStart", Iso(r.QuarterHourStart));
        w.WriteString("channelAccountId", r.ChannelAccountId);
        w.WriteNumber("replies", r.Replies);
        w.WriteEndObject();
    }

    private static void WriteAnnouncement(Utf8JsonWriter w, DataSubjectExportAnnouncement r)
    {
        w.WriteStartObject();
        w.WriteString("announcementId", r.Id);
        w.WriteString("title", r.Title);
        w.WriteString("body", r.Body);
        w.WriteNumber("level", r.Level);
        w.WriteString("startsAt", Iso(r.StartsAt));
        w.WriteString("endsAt", Iso(r.EndsAt));
        WriteNullableDate(w, "withdrawnAt", r.WithdrawnAt);
        w.WriteString("createdAt", Iso(r.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteAnnouncementReceipt(Utf8JsonWriter w, DataSubjectExportAnnouncementReceipt r)
    {
        w.WriteStartObject();
        w.WriteString("announcementId", r.AnnouncementId);
        w.WriteString("confirmedAt", Iso(r.CreatedAt));
        w.WriteEndObject();
    }

    private static void WriteSession(Utf8JsonWriter w, DataSubjectExportSession r)
    {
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

        w.WriteEndObject();
    }
}
