// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>One contact of an exported customer: the customer's own row, or one that was merged into it.</summary>
public sealed record DataSubjectExportContact(
    Guid ContactId,
    Guid? MergedIntoId,
    string DisplayName,
    string? NameGivenByOrganization,
    string NameFromChannel,
    string? Phone,
    short PhoneSource,
    bool HasPicture,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    short BirthDay,
    short BirthMonth,
    short BirthYear,
    string Email,
    short Gender);

/// <summary>The customer as one channel knows them.</summary>
public sealed record DataSubjectExportContactIdentity(
    Guid ContactId,
    short ChannelKind,
    string ProviderUserId,
    string DisplayName,
    string? AvatarUrl,
    DateTimeOffset CreatedAt);

/// <summary>A direct conversation with the customer.</summary>
public sealed record DataSubjectExportContactConversation(
    Guid ConversationId,
    Guid ContactId,
    short ChannelKind,
    DateTimeOffset StartedAt,
    DateTimeOffset? LastMessageAt);

/// <summary>A message or an internal note of a direct conversation. It names no member.</summary>
public sealed record DataSubjectExportContactMessage(
    Guid ConversationId,
    long Seq,
    Guid MessageId,
    short Direction,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RecalledAt,
    string Body,
    short CustomerReaction);

/// <summary>Metadata of a file attached to a message or a note; never its bytes.</summary>
public sealed record DataSubjectExportContactAttachment(
    Guid ConversationId,
    long Seq,
    Guid MessageId,
    Guid? ObjectId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset? AttachmentRemovedAt = null);

/// <summary>A tag on a conversation with the customer.</summary>
public sealed record DataSubjectExportContactTag(Guid ConversationId, string Name, DateTimeOffset AddedAt);

/// <summary>A deal with the customer.</summary>
public sealed record DataSubjectExportContactDeal(
    Guid DealId,
    Guid ContactId,
    string Step,
    short ChannelKind,
    string Need,
    long? Amount,
    short Outcome,
    short LostReason,
    DateTimeOffset OpenedAt,
    DateTimeOffset ChangedAt,
    DateTimeOffset? ClosedAt);

/// <summary>A follow-up about the customer.</summary>
public sealed record DataSubjectExportContactFollowUp(
    Guid FollowUpId,
    Guid ContactId,
    Guid ConversationId,
    short Kind,
    string Note,
    DateTimeOffset DueAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RemindedAt,
    DateTimeOffset? DoneAt,
    DateTimeOffset? CancelledAt);

/// <summary>The card of one friend request the customer sent: its state and times only.</summary>
public sealed record DataSubjectExportContactFriendRequest(
    Guid ConversationId,
    long Seq,
    short State,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ClosedAt);

/// <summary>A step a deal with the customer reached, and when. Never who moved it.</summary>
public sealed record DataSubjectExportContactDealStep(Guid DealId, Guid StepId, string Step, DateTimeOffset ChangedAt);

/// <summary>A merge into the customer's record, and when. Never who did it.</summary>
public sealed record DataSubjectExportContactMerge(Guid SurvivorContactId, Guid MergedContactId, DateTimeOffset MergedAt);

/// <summary>An earlier data-subject request about the customer. Never who asked for it.</summary>
public sealed record DataSubjectExportContactRequest(short Kind, short Status, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);
