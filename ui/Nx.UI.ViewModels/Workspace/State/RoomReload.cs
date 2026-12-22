// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// What happened to the rooms while one load of the room list ran. It is filled only between
/// <see cref="RoomList.BeginReload"/> and the reconcile or disposal, so it does not grow with the session.
/// </summary>
internal sealed class RoomReload : IDisposable
{
    private readonly RoomList _owner;

    public RoomReload(RoomList owner) => _owner = owner;

    /// <summary>The head and read position of each room when the list was asked for.</summary>
    public Dictionary<Guid, (long Seq, long ReadSeq)> Start { get; } = [];

    public Dictionary<Guid, RoomNews> Rooms { get; } = [];

    public RoomNews For(Guid roomId)
    {
        if (!this.Rooms.TryGetValue(roomId, out RoomNews? news))
        {
            this.Rooms[roomId] = news = new RoomNews();
        }

        return news;
    }

    public void Dispose() => _owner.EndReload(this);
}

/// <summary>What one room got during a load.</summary>
internal sealed class RoomNews
{
    /// <summary>The <see cref="RoomFacts"/> bits written.</summary>
    public ulong Changed { get; set; }

    public bool IsRemoved { get; set; }

    /// <summary>Added here, so a list without it does not take it away.</summary>
    public bool IsPresent { get; set; }

    /// <summary>A pushed sync gave the facts the room itself has.</summary>
    public bool IsSynced { get; set; }

    /// <summary>The newest message that arrived as a new one, own messages included: it moves its room up.</summary>
    public (long Seq, DateTimeOffset At)? Arrived { get; set; }

    /// <summary>A whole conversation the server pushed: its counts were computed by the same rules as a list's.</summary>
    public ConversationRoomItem? Pushed { get; set; }

    /// <summary>Preferences pushed for a room the cache did not hold yet.</summary>
    public ConversationRoomItem? Preferences { get; set; }

    /// <summary>The highest sequence a message brought.</summary>
    public long Head { get; set; }

    /// <summary>The messages that counted as unread, so that those the list already counts can be left out.</summary>
    public List<(long Seq, bool IsMention)> Counted { get; } = [];

    /// <summary>How far the room was read here or on another device.</summary>
    public long ReadSeq { get; set; }

    /// <summary>The last read state that came with its own mention count, and how many messages had been counted by then.</summary>
    public (long Seq, int Mentions, int CountedBefore)? ReadState { get; set; }

    /// <summary>The message whose preview the room shows; <see langword="null"/> when the cached room holds the preview.</summary>
    public ChatMessageItem? Preview { get; set; }

    /// <summary>The sequence behind the preview; <see cref="long.MaxValue"/> when only the cache knows it.</summary>
    public long? PreviewSeq { get; set; }
}
