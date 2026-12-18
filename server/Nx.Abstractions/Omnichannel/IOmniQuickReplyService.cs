// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of listing quick replies and topics.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Topics">Topics ordered for display.</param>
/// <param name="QuickReplies">Organization replies plus the caller's personal replies.</param>
public readonly record struct OmniQuickReplyListResult(
    OpStatus Status,
    IReadOnlyList<OmniQuickReplyTopicRecord> Topics,
    IReadOnlyList<OmniQuickReplyRecord> QuickReplies);

/// <summary>Result of creating or updating a quick reply.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="QuickReplyId">The quick reply id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct OmniQuickReplyUpsertOutcome(OpStatus Status, Guid QuickReplyId);

/// <summary>Result of creating or updating a topic.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="TopicId">The topic id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct OmniQuickReplyTopicUpsertOutcome(OpStatus Status, Guid TopicId);

/// <summary>Input for creating or updating a quick reply. The owner is always the caller for personal scope.</summary>
public sealed record UpsertOmniQuickReplyCommand
{
    /// <summary>Existing id, or <see cref="Guid.Empty"/> to create.</summary>
    public Guid QuickReplyId { get; init; }

    /// <summary>Requested scope.</summary>
    public QuickReplyScope Scope { get; init; }

    /// <summary>Topic, or <see cref="Guid.Empty"/> for none.</summary>
    public Guid TopicId { get; init; }

    /// <summary>Raw shortcut (a leading slash is accepted).</summary>
    public string Shortcut { get; init; } = string.Empty;

    /// <summary>Display title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Template body.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Attachment storage objects.</summary>
    public IReadOnlyList<Guid> AttachmentObjectIds { get; init; } = [];

    /// <summary>Client-side send-immediately hint.</summary>
    public bool SendImmediately { get; init; }

    /// <summary>Display order.</summary>
    public int SortOrder { get; init; }
}

/// <summary>Quick replies and topics: organization scope needs <c>omnichannel.quick_reply.manage</c>, personal scope needs <c>conversation.handle</c>.</summary>
public interface IOmniQuickReplyService
{
    /// <summary>Lists topics and the quick replies visible to the caller.</summary>
    Task<OmniQuickReplyListResult> ListAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Creates or updates a quick reply.</summary>
    Task<OmniQuickReplyUpsertOutcome> UpsertAsync(RequestContext context, UpsertOmniQuickReplyCommand command, CancellationToken ct = default);

    /// <summary>Deletes a quick reply.</summary>
    Task<OpStatus> DeleteAsync(RequestContext context, Guid quickReplyId, CancellationToken ct = default);

    /// <summary>Creates or updates a topic (<c>omnichannel.quick_reply.manage</c>).</summary>
    Task<OmniQuickReplyTopicUpsertOutcome> UpsertTopicAsync(
        RequestContext context,
        Guid topicId,
        string name,
        uint colorArgb,
        int sortOrder,
        CancellationToken ct = default);

    /// <summary>Deletes a topic (<c>omnichannel.quick_reply.manage</c>).</summary>
    Task<OpStatus> DeleteTopicAsync(RequestContext context, Guid topicId, CancellationToken ct = default);
}
