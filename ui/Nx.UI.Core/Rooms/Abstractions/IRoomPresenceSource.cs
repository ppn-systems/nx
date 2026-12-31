// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Port for ephemeral room presence: other members' typing and read positions. Events may be raised on any thread and
/// never carry the local member's own activity.
/// </summary>
public interface IRoomPresenceSource : IDisposable
{
    /// <summary>Raised with <c>(roomId, memberId, isTyping)</c> when another member starts or stops typing.</summary>
    event Action<Guid, Guid, bool>? TypingChanged;

    /// <summary>Raised with <c>(roomId, memberId, lastReadSeq)</c> when another member of a small room advances their read position.</summary>
    event Action<Guid, Guid, long>? ReadReceived;

    /// <summary>Loads the other members' read positions for <paramref name="roomId"/>.</summary>
    Task<RoomReadReceiptSummary> LoadReadStatesAsync(Guid roomId, CancellationToken ct);

    /// <summary>Tells the room whether the local member is typing.</summary>
    Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default);
}
