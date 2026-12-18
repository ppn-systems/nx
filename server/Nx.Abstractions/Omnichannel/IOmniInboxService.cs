// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of a filtered inbox query.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Rows">Matching rows of this page, in sort order.</param>
/// <param name="HasMore">Whether another page exists.</param>
/// <param name="NextCursorSortKeyUnixMs">Cursor sort key of the last row (millisecond-truncated), or <c>0</c>.</param>
/// <param name="NextCursorConversationId">Cursor conversation of the last row, or <see cref="Guid.Empty"/>.</param>
public readonly record struct OmniInboxQueryResult(
    OpStatus Status,
    IReadOnlyList<OmniConversationSummary> Rows,
    bool HasMore,
    long NextCursorSortKeyUnixMs,
    Guid NextCursorConversationId);

/// <summary>Result of reading a contact profile.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Contact">The profile, or <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct OmniContactResult(OpStatus Status, OmniContactProfile? Contact);

/// <summary>Result of marking many conversations read.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Updated">Number of conversations whose read position moved.</param>
public readonly record struct OmniBulkReadOutcome(OpStatus Status, int Updated);

/// <summary>
/// The filtered inbox, contact profile, and bulk read marking. Every operation re-checks permissions and conversation
/// visibility server-side and never logs search text or phone numbers.
/// </summary>
public interface IOmniInboxService
{
    /// <summary>Runs a filtered, optionally text-searched query for the caller (<c>omnichannel.conversation.read</c>).</summary>
    Task<OmniInboxQueryResult> QueryAsync(
        RequestContext context,
        OmniInboxQuery query,
        long cursorSortKeyUnixMs,
        Guid cursorConversationId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Reads a contact profile (<c>omnichannel.conversation.read</c> plus visibility of one of its conversations, or assign).</summary>
    Task<OmniContactResult> GetContactAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Sets the agent-edited name and phone (<c>omnichannel.conversation.handle</c> plus visibility). An empty string clears.
    /// </summary>
    Task<OpStatus> UpdateContactAsync(RequestContext context, Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>Marks up to 100 conversations read; invisible or unknown ids are skipped, not an error.</summary>
    Task<OmniBulkReadOutcome> BulkMarkReadAsync(RequestContext context, IReadOnlyList<Guid> conversationIds, CancellationToken ct = default);
}
