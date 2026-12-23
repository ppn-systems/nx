// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.QuickReplies;

namespace Nx.Domain.Omnichannel.QuickReplies;

/// <summary>A quick reply template.</summary>
public sealed record QuickReplyRecord
{
    /// <summary>Quick reply identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Visibility scope.</summary>
    public required QuickReplyScope Scope { get; init; }

    /// <summary>Owner for personal replies, otherwise <see langword="null"/>.</summary>
    public Guid? OwnerMemberId { get; init; }

    /// <summary>Normalized shortcut (no slash, lower-case).</summary>
    public required string Shortcut { get; init; }

    /// <summary>Display title.</summary>
    public required string Title { get; init; }

    /// <summary>Template body with optional variables.</summary>
    public required string Body { get; init; }

    /// <summary>Attachment storage objects (committed images of the organization).</summary>
    public IReadOnlyList<Guid> AttachmentObjectIds { get; init; } = [];

    /// <summary>Client-side hint: submit without editing when chosen. The server never auto-sends.</summary>
    public bool SendImmediately { get; init; }

    /// <summary>Display order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>Outcome of a quick reply write in the store.</summary>
public enum QuickReplyWriteStatus
{
    /// <summary>The write was applied.</summary>
    Ok = 0,

    /// <summary>The target does not exist (or is not visible to the caller).</summary>
    NotFound = 1,

    /// <summary>The shortcut is already used within the same scope.</summary>
    Conflict = 2,

    /// <summary>The scope already holds the maximum number of quick replies.</summary>
    LimitReached = 3,

    /// <summary>A file of the reply was deleted or queued for deletion after it was checked; nothing was stored.</summary>
    AttachmentUnavailable = 4,
}

/// <summary>Result of creating or updating a quick reply.</summary>
/// <param name="Status">Write outcome.</param>
/// <param name="QuickReply">The stored quick reply when <paramref name="Status"/> is <see cref="QuickReplyWriteStatus.Ok"/>.</param>
public readonly record struct QuickReplyUpsertResult(QuickReplyWriteStatus Status, QuickReplyRecord? QuickReply);
