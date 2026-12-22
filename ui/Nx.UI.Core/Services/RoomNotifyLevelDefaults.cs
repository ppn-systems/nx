// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Resolves a stored notification level to the effective level, mirroring the server notification policy defaults.
/// </summary>
public static class RoomNotifyLevelDefaults
{
    /// <summary>Resolves <see cref="NotifyLevel.Default"/> by room kind; any other stored value is returned unchanged.</summary>
    public static NotifyLevel Resolve(ConversationKind kind, NotifyLevel stored)
        => stored != NotifyLevel.Default
            ? stored
            : kind == ConversationKind.PublicChannel ? NotifyLevel.Mentions : NotifyLevel.All;
}
