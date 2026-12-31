// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// Autocomplete suggestion source kind in the composer.
/// </summary>
public enum ComposerSuggestionKind
{
    /// <summary>Room/organization member mention triggered by <c>@</c>.</summary>
    Mention = 0,

    /// <summary>Omnichannel quick-reply template triggered by <c>/</c>.</summary>
    QuickReply = 1,

    /// <summary>Room-wide <c>@all</c> mention triggered by <c>@</c>.</summary>
    MentionAll = 2,
}
