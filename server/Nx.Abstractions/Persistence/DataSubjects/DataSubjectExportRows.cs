// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>Profile columns exported for a member (never the password hash).</summary>
public sealed record DataSubjectExportProfile(
    Guid MemberId,
    string DisplayName,
    string? Email,
    string PhoneNumber,
    string Bio,
    short Gender,
    short BirthDay,
    short BirthMonth,
    short BirthYear,
    short Status,
    IReadOnlyList<string> RoleSlugs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    Guid? AvatarObjectId,
    Guid? CoverObjectId,
    DateTimeOffset? ErasedAt);

/// <summary>One room membership row of the exported member.</summary>
public sealed record DataSubjectExportMembership(
    Guid RoomId,
    short RoomKind,
    short Role,
    DateTimeOffset JoinedAt,
    long LastReadSeq,
    long ClearedBeforeSeq);

/// <summary>One authored message (including recalled and expired rows).</summary>
public sealed record DataSubjectExportMessage(
    Guid MessageId,
    Guid RoomId,
    long RoomSeq,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    DateTimeOffset? RecalledAt,
    short Kind,
    Guid? ReplyToMessageId,
    string? Body,
    Guid? AttachmentObjectId,
    DateTimeOffset? AttachmentRemovedAt = null);

/// <summary>Metadata of one stored object uploaded by the member or attached to a message they authored (never file bytes).</summary>
public sealed record DataSubjectExportAttachment(
    Guid ObjectId,
    short Purpose,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CommittedAt);

/// <summary>One audit row where the member is actor or target.</summary>
public sealed record DataSubjectExportAuditEvent(
    Guid Id,
    short Action,
    DateTimeOffset CreatedAt,
    short TargetKind,
    Guid? TargetId,
    Guid? ActorMemberId,
    Guid? TargetMemberId,
    string? DetailJson);

/// <summary>One customer wait the member ended (a figure about their work).</summary>
public sealed record DataSubjectExportAnsweredWait(Guid ConversationId, DateTimeOffset StartedAt, DateTimeOffset EndedAt);

/// <summary>The member's replies to customers in one quarter hour.</summary>
public sealed record DataSubjectExportReplyCount(DateTimeOffset QuarterHourStart, Guid ChannelAccountId, int Replies);

/// <summary>One vote of the member on a poll with names. Votes on anonymous polls are not exported.</summary>
public sealed record DataSubjectExportPollVote(Guid RoomId, Guid MessageId, IReadOnlyList<string> ChosenOptions, DateTimeOffset VotedAt);

/// <summary>The options of one poll the member created; the question is the message.</summary>
public sealed record DataSubjectExportPoll(Guid RoomId, Guid MessageId, IReadOnlyList<string> Options);

/// <summary>
/// One note or reminder on a room's board that the member created. The author of a board item is its creator: an edit by
/// a moderator keeps it, so the title and the content may hold text someone else wrote.
/// </summary>
public sealed record DataSubjectExportBoardItem(
    Guid ItemId,
    Guid RoomId,
    short Kind,
    string Title,
    string Content,
    DateTimeOffset? DueAt,
    bool IsPinned,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// One friend request the member sent or received; the other person is an id only. <see cref="Greeting"/> and
/// <see cref="Source"/> are what the sender wrote and are null on a request the member received.
/// </summary>
public sealed record DataSubjectExportFriendRequest(
    Guid RequestId,
    Guid OtherMemberId,
    bool Sent,
    string? Greeting,
    string? Source,
    short Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One vote, end or create the member sent to a platform: the kind, how it ended and when. No question, option or choice is kept.</summary>
public sealed record DataSubjectExportPollAction(short Kind, short Status, DateTimeOffset CreatedAt);

/// <summary>One private conversation label of the member.</summary>
public sealed record DataSubjectExportConversationLabel(Guid LabelId, string Name, short ColorIndex, int SortOrder, DateTimeOffset UpdatedAt);

/// <summary>One reaction of the member to a message.</summary>
public sealed record DataSubjectExportReaction(Guid RoomId, Guid MessageId, string Emoji, DateTimeOffset CreatedAt);

/// <summary>One privacy-notice acknowledgement.</summary>
public sealed record DataSubjectExportAck(int NoticeVersion, DateTimeOffset AcknowledgedAt);

/// <summary>One device session (no token hashes).</summary>
public sealed record DataSubjectExportSession(
    Guid Id,
    string DeviceName,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? RevokedAt,
    short? RevokeReason);

/// <summary>One personal quick reply of the member (attachment ids only, never file bytes).</summary>
public sealed record DataSubjectExportQuickReply(
    Guid Id,
    string Shortcut,
    string Title,
    string Body,
    IReadOnlyList<Guid> AttachmentObjectIds,
    bool SendImmediately,
    int SortOrder,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One pipeline of deals the member made for themselves.</summary>
public sealed record DataSubjectExportDealPipeline(Guid Id, string Name, bool Archived, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>One announcement the member wrote.</summary>
public sealed record DataSubjectExportAnnouncement(
    Guid Id,
    string Title,
    string Body,
    short Level,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? WithdrawnAt,
    DateTimeOffset CreatedAt);

/// <summary>One announcement the member closed or confirmed.</summary>
public sealed record DataSubjectExportAnnouncementReceipt(Guid AnnouncementId, DateTimeOffset CreatedAt);

/// <summary>One group message authored by a group sender (attachment metadata only, never file bytes).</summary>
public sealed record DataSubjectExportGroupMessage(
    Guid MessageId,
    Guid ConversationId,
    long Seq,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RecalledAt,
    string Body,
    string? SenderDisplayName,
    Guid? AttachmentObjectId,
    string AttachmentFileName,
    string AttachmentContentType,
    long AttachmentSizeBytes,
    IReadOnlyList<string> PollOptions,
    DateTimeOffset? AttachmentRemovedAt = null);

/// <summary>One outbound @mention addressing a group sender: where it sits in a message. Never carries text or other people's ids.</summary>
public sealed record DataSubjectExportGroupMention(
    Guid MessageId,
    Guid ConversationId,
    long Seq,
    short Ordinal,
    int Offset,
    int Length);

/// <summary>Another member the member has as a contact, and since when.</summary>
public sealed record DataSubjectExportFriendship(Guid OtherMemberId, DateTimeOffset Since);

/// <summary>A room invitation the member sent or received.</summary>
public sealed record DataSubjectExportRoomInvitation(
    Guid InvitationId,
    Guid RoomId,
    Guid OtherMemberId,
    bool Sent,
    short Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A device of the member registered for push. Never the token.</summary>
public sealed record DataSubjectExportDevice(short Platform, string Locale, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? InvalidatedAt);

/// <summary>An organization unit the member is in.</summary>
public sealed record DataSubjectExportOrganizationUnit(Guid UnitId, string Name, DateTimeOffset AssignedAt);

/// <summary>A pipeline of deals the member is listed on.</summary>
public sealed record DataSubjectExportPipelineMembership(Guid PipelineId, string Name, bool Archived);

/// <summary>Where the member was mentioned. Never the text.</summary>
public sealed record DataSubjectExportMention(Guid RoomId, long Seq, DateTimeOffset CreatedAt);

/// <summary>A message the member hid from their own view. Never the text.</summary>
public sealed record DataSubjectExportHiddenMessage(Guid MessageId, Guid RoomId, long Seq, DateTimeOffset HiddenAt);

/// <summary>How far the member read one customer conversation.</summary>
public sealed record DataSubjectExportConversationRead(Guid ConversationId, long LastReadSeq, DateTimeOffset UpdatedAt);

/// <summary>The member's availability as an agent.</summary>
public sealed record DataSubjectExportAgentAvailability(short Availability, DateTimeOffset UpdatedAt);

/// <summary>The member's place in the distribution of one channel account.</summary>
public sealed record DataSubjectExportAgentPlace(
    Guid ChannelAccountId,
    int? Weight,
    int? SortOrder,
    DateTimeOffset? LastAssignedAt,
    int? CyclePosition,
    int? CycleRemaining);
