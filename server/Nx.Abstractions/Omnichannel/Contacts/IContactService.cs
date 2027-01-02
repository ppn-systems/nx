// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Contacts;

namespace Nx.Abstractions.Omnichannel.Contacts;

/// <summary>Result of reading a contact profile.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Contact">The profile, or <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct ContactResult(OpStatus Status, ContactProfile? Contact);

/// <summary>Result of asking for the contacts with the same phone number.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Duplicates">Empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct PhoneDuplicatesResult(OpStatus Status, IReadOnlyList<PhoneDuplicate> Duplicates);

/// <summary>
/// The contact profile and contact merge. Every operation re-checks permissions and conversation
/// visibility server-side and never logs search text or phone numbers.
/// </summary>
public interface IContactService
{
    /// <summary>
    /// The other contacts with the phone number of one contact: the caller needs what <see cref="GetContactAsync"/> needs for it
    /// and is told only of those the caller may see.
    /// </summary>
    Task<PhoneDuplicatesResult> ListPhoneDuplicatesAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>Reads a contact profile (<c>omnichannel.conversation.read</c> plus visibility of one of its conversations, or assign).</summary>
    Task<ContactResult> GetContactAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Sets the agent-edited name and phone (<c>omnichannel.conversation.handle</c> plus visibility). An empty string clears.
    /// A contact that was merged into another one is <see cref="OpStatus.Conflict"/> and nothing is written; a caller who may not
    /// see the customer gets <see cref="OpStatus.NotFound"/> and learns nothing of a merge.
    /// </summary>
    Task<OpStatus> UpdateContactAsync(RequestContext context, Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>
    /// Folds up to ten other contacts of the organization into <paramref name="targetContactId"/> (<c>omnichannel.conversation.handle</c>).
    /// Unknown ids and ids of other organizations are <see cref="OpStatus.NotFound"/>; nothing is written unless the result is <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<OpStatus> MergeContactsAsync(RequestContext context, Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);
}
