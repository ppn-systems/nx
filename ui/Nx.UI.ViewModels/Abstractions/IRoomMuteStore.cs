// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Abstractions;

/// <summary>Room preference state the mute coordinator reads and updates without knowing the cache behind it.</summary>
public interface IRoomMuteStore
{
    /// <summary>Copies pin, mute, notify level and hide from <paramref name="fresh"/> onto cached internal rooms; true when any room changed.</summary>
    bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh);

    /// <summary>Clears <c>IsMuted</c> on every room whose timed mute has passed; true when any room changed.</summary>
    bool ExpireMutes(DateTimeOffset nowUtc);

    /// <summary>Earliest timed (non-indefinite) mute deadline among muted rooms, or <see langword="null"/> when there is none.</summary>
    DateTimeOffset? NextMuteExpiry(DateTimeOffset nowUtc);
}
