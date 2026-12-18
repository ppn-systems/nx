// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Read and write port for the filtered inbox, the contact profile, and bulk read marking.
/// Every operation is scoped by <see cref="OrganizationId"/> (fail-closed) and never logs search text or phones.
/// </summary>
public interface IInboxQueryStore
{
    /// <summary>
    /// Runs a filtered, optionally text-searched inbox query with keyset paging. <paramref name="cursorSortKeyUnixMs"/> of
    /// <c>0</c> starts at the first page; the key is the latest message time (<c>LastMessageDesc</c>) or the waiting-since
    /// time (<c>WaitingLongest</c>) truncated to milliseconds. With <paramref name="applyVisibility"/> the inbox
    /// visibility mode of each channel account is enforced for <paramref name="memberId"/>.
    /// </summary>
    Task<InboxPage> QueryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        InboxQuery query,
        long cursorSortKeyUnixMs,
        Guid cursorConversationId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Gets inbox rows  for specific conversations; unknown ids are omitted.</summary>
    Task<IReadOnlyList<ConversationSummary>> GetRowsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the ids among <paramref name="conversationIds"/> that exist in the organization and, when
    /// <paramref name="applyVisibility"/> is set, that the inbox visibility mode of their channel account lets
    /// <paramref name="memberId"/> see. Unknown ids and ids of other organizations are omitted without error; the order
    /// of the result is not significant. At most 100 ids per call.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListVisibleConversationIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>Gets a contact profile, following <c>merged_into_id</c> to the surviving contact; <see langword="null"/> when unknown.</summary>
    Task<ContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Sets the agent-edited name and phone. A <see langword="null"/> <paramref name="displayNameOverride"/> clears the override
    /// (the name reverts to the provider name); a <see langword="null"/> <paramref name="phone"/> clears the phone
    /// (<c>phone_source = 0</c>), a value sets it with <c>phone_source = 2</c>. Returns the updated surviving profile, or <see langword="null"/>.
    /// </summary>
    Task<ContactProfile?> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Advances the member's read position to the head of each conversation and returns the ids whose position actually moved.
    /// </summary>
    Task<IReadOnlyList<Guid>> BulkMarkReadAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);
}
