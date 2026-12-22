// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Immutable snapshot of the user preference flags that the workspace reads on its hot paths.</summary>
public sealed record WorkspacePreferences
{
    /// <summary>True when stored drafts are restored when a room is selected.</summary>
    public bool AutoRestoreDrafts { get; init; } = true;

    /// <summary>True when the typing indicator is sent to the server.</summary>
    public bool SendTypingIndicator { get; init; } = true;

    /// <summary>True when media of synced messages is preloaded.</summary>
    public bool AutoPreloadMediaOnSync { get; init; } = true;

    /// <summary>True when clipboard links are suggested in the composer.</summary>
    public bool SuggestClipboardLinks { get; init; }

    /// <summary>True when <c>@</c> mention suggestions are shown.</summary>
    public bool EnableMentionSuggestions { get; init; } = true;

    /// <summary>True when quick reply suggestions are shown.</summary>
    public bool EnableQuickReplySuggestions { get; init; } = true;

    /// <summary>True when emoji shortcuts are expanded in the composer.</summary>
    public bool EnableEmojiShortcuts { get; init; } = true;

    /// <summary>True when the signed-in user's online presence indicator is visible.</summary>
    public bool ShowOnlineStatus { get; init; } = true;

    /// <summary>Copies the eight workspace flags from <paramref name="preferences"/>.</summary>
    /// <param name="preferences">Live user preferences.</param>
    /// <returns>The immutable snapshot.</returns>
    public static WorkspacePreferences From(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return new WorkspacePreferences
        {
            AutoRestoreDrafts = preferences.AutoRestoreDrafts,
            SendTypingIndicator = preferences.SendTypingIndicator,
            AutoPreloadMediaOnSync = preferences.AutoPreloadMediaOnSync,
            SuggestClipboardLinks = preferences.SuggestClipboardLinks,
            EnableMentionSuggestions = preferences.EnableMentionSuggestions,
            EnableQuickReplySuggestions = preferences.EnableQuickReplySuggestions,
            EnableEmojiShortcuts = preferences.EnableEmojiShortcuts,
            ShowOnlineStatus = preferences.ShowOnlineStatus,
        };
    }
}
