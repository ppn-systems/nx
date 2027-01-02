// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.UI.ViewModels.Workspace.Rooms.Board;

/// <summary>What the board says of its own when the server refuses to add an item.</summary>
internal static class BoardRefusal
{
    /// <summary>The text for a full board, or <see langword="null"/> for a status the action notice words itself.</summary>
    internal static string? Text(LocalizationService localization, OpStatus status)
        => status == OpStatus.Conflict
            ? localization.Format(nameof(LocalizationService.BoardFullFormat), ComposerLimits.BoardItemsPerRoom)
            : null;
}
