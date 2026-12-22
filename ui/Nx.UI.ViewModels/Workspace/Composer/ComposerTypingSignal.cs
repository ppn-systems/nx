// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>Tells the open room when the member starts and stops typing.</summary>
public sealed class ComposerTypingSignal
{
    private readonly Action<Guid, bool> _send;
    private bool _lastSentTypingState;
    private Guid _lastTypingRoomId;

    /// <summary>Initializes a new <see cref="ComposerTypingSignal"/> that sends a room id and a typing state.</summary>
    public ComposerTypingSignal(Action<Guid, bool> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        _send = send;
    }

    /// <summary>True when the composer is actively broadcasting a typing state.</summary>
    public bool IsShowingTypingIndicator { get; private set; }

    /// <summary>Applies whether the member is now typing in <paramref name="roomId"/>.</summary>
    public void Update(Guid roomId, bool shouldBeTyping)
    {
        this.IsShowingTypingIndicator = shouldBeTyping;
        if (!shouldBeTyping && _lastSentTypingState == shouldBeTyping && _lastTypingRoomId == roomId)
        {
            return;
        }

        if (_lastSentTypingState && _lastTypingRoomId != Guid.Empty && _lastTypingRoomId != roomId)
        {
            _send(_lastTypingRoomId, false);
        }

        if (roomId != Guid.Empty && (shouldBeTyping || _lastSentTypingState))
        {
            _lastSentTypingState = shouldBeTyping;
            _lastTypingRoomId = roomId;
            _send(roomId, shouldBeTyping);
        }
        else
        {
            _lastSentTypingState = false;
            _lastTypingRoomId = roomId;
        }
    }

    /// <summary>Ends a typing state the last room was told about.</summary>
    public void Stop()
    {
        if (_lastSentTypingState)
        {
            _lastSentTypingState = false;
            this.IsShowingTypingIndicator = false;
            _send(_lastTypingRoomId, false);
        }
    }
}
