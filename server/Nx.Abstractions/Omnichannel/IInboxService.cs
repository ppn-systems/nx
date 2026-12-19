// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of reading a contact profile.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Contact">The profile, or <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct ContactResult(OpStatus Status, ContactProfile? Contact);

/// <summary>Result of marking many conversations read.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Updated">Number of conversations whose read position moved.</param>
public readonly record struct BulkReadOutcome(OpStatus Status, int Updated);

/// <summary>
/// The contact profile and bulk read marking. Every operation re-checks permissions and conversation
/// visibility server-side and never logs search text or phone numbers.
/// </summary>
public interface IInboxService
{
    /// <summary>Reads a contact profile (<c>omnichannel.conversation.read</c> plus visibility of one of its conversations, or assign).</summary>
    Task<ContactResult> GetContactAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Sets the agent-edited name and phone (<c>omnichannel.conversation.handle</c> plus visibility). An empty string clears.
    /// </summary>
    Task<OpStatus> UpdateContactAsync(RequestContext context, Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>
    /// Folds up to ten other contacts of the organization into <paramref name="targetContactId"/> (<c>omnichannel.conversation.handle</c>).
    /// Unknown ids and ids of other organizations are <see cref="OpStatus.NotFound"/>; nothing is written unless the result is <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<OpStatus> MergeContactsAsync(RequestContext context, Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);

    /// <summary>Marks up to 100 conversations read; invisible or unknown ids are skipped, not an error.</summary>
    Task<BulkReadOutcome> BulkMarkReadAsync(RequestContext context, IReadOnlyList<Guid> conversationIds, CancellationToken ct = default);
}
