// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>The filtered customer inbox of the server. Nothing it answers is stored on the device.</summary>
public interface IInboxClient
{
    /// <summary>
    /// A marker of a listed conversation changed that the conversation list does not hold. May be raised on any thread.
    /// </summary>
    event Action<ConversationRoomItem>? RowChanged;

    /// <summary>Loads the page of the conversations that match <paramref name="filter"/> after <paramref name="after"/>.</summary>
    Task<InboxPage> LoadAsync(InboxFilter filter, InboxKey? after, CancellationToken ct = default);

    /// <summary>Loads the numbers of the choices that carry one.</summary>
    Task<InboxTotals> LoadTotalsAsync(CancellationToken ct = default);
}
