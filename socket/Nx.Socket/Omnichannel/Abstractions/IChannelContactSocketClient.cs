// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Contacts;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Customer contacts.</summary>
public interface IChannelContactSocketClient
{
    /// <summary>Fetches a contact profile.</summary>
    Task<GetChannelContactOutcome> GetChannelContactAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Asks which other contacts have the phone number of a contact.</summary>
    Task<ListPhoneDuplicatesOutcome> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Updates the agent display-name override and phone of a contact (empty clears).</summary>
    Task<OpStatus> UpdateChannelContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>Folds up to ten other contacts into <paramref name="targetContactId"/> (the survivor); conversations, tags and notes follow.</summary>
    Task<OpStatus> MergeChannelContactsAsync(Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);

    /// <summary>Subscribes to contact profile change pushes.</summary>
    IDisposable SubscribeChannelContactChanged(Action<ChannelContactSnapshot> callback);
}
