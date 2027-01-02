// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>The customer contact behind a conversation: its name and phone, and the other records of the same person.</summary>
public interface ICustomerContactWorkspaceSession
{
    /// <summary>Updates the display name and phone number of the contact of an omnichannel conversation.</summary>
    Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default);

    /// <summary>
    /// The other customers with the phone number of the contact <paramref name="contactId"/>, the latest conversation first.
    /// Empty also when there was no answer.
    /// </summary>
    Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Folds the contacts <paramref name="sourceContactIds"/> into the contact of the omnichannel conversation
    /// <paramref name="roomId"/> (the survivor). Conversations, tags and notes of the sources move to the survivor.
    /// </summary>
    Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);

    /// <summary>Loads the agent-visible phone number of the contact of an omnichannel conversation.</summary>
    Task<(OpStatus Status, string Phone)> LoadCustomerPhoneAsync(Guid roomId, CancellationToken ct = default);
}
