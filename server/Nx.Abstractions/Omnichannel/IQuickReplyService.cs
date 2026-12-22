// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of listing quick replies.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="QuickReplies">Organization replies plus the caller's personal replies.</param>
public readonly record struct QuickReplyListResult(
    OpStatus Status,
    IReadOnlyList<QuickReplyRecord> QuickReplies);

/// <summary>Result of creating or updating a quick reply.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="QuickReplyId">The quick reply id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct QuickReplyUpsertOutcome(OpStatus Status, Guid QuickReplyId);

/// <summary>Input for creating or updating a quick reply template. The owner is always the caller for personal scope.</summary>
public sealed record UpsertQuickReplyTemplateCommand
{
    /// <summary>Existing id, or <see cref="Guid.Empty"/> to create.</summary>
    public Guid QuickReplyId { get; init; }

    /// <summary>Requested scope.</summary>
    public QuickReplyScope Scope { get; init; }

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

/// <summary>Quick replies: organization scope needs <c>omnichannel.quick_reply.manage</c>, personal scope needs <c>conversation.handle</c>.</summary>
public interface IQuickReplyService
{
    /// <summary>Lists the quick replies visible to the caller.</summary>
    Task<QuickReplyListResult> ListAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Creates or updates a quick reply.</summary>
    Task<QuickReplyUpsertOutcome> UpsertAsync(RequestContext context, UpsertQuickReplyTemplateCommand command, CancellationToken ct = default);

    /// <summary>Deletes a quick reply.</summary>
    Task<OpStatus> DeleteAsync(RequestContext context, Guid quickReplyId, CancellationToken ct = default);
}
