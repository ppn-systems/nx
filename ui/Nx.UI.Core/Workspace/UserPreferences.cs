// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Workspace;

/// <summary>
/// Persisted user preferences for language, appearance, privacy, notifications, messaging, and shortcuts.
/// </summary>
public sealed record UserPreferences
{
    /// <summary>Preferred UI language.</summary>
    public AppLocale Locale { get; init; } = AppLocale.Vietnamese;

    /// <summary>Whether to start automatically when the OS boots; <see langword="null"/> until chosen, where the platform decides.</summary>
    public bool? StartsWithSystem { get; init; }

    /// <summary>
    /// Whether closing the window ends the app instead of leaving it running in the tray. Stored as the exception, so
    /// that a file written before it existed keeps the app running.
    /// </summary>
    public bool QuitsOnClose { get; init; }

    /// <summary>Whether the member was told once that a closed window leaves the app running.</summary>
    public bool KnowsItKeepsRunning { get; init; }

    /// <summary>Whether to remember the last signed-in organization and email.</summary>
    public bool RememberLastSignIn { get; init; } = true;

    /// <summary>Whether to lock the workspace automatically when idle.</summary>
    public bool LockOnIdle { get; init; }

    /// <summary>Whether to send typing indicators while composing.</summary>
    public bool SendTypingIndicator { get; init; } = true;

    /// <summary>Whether to preload image previews during sync.</summary>
    public bool AutoPreloadMediaOnSync { get; init; } = true;

    /// <summary>Preferred Light/Dark/System theme.</summary>
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>
    /// Whether a stored <see cref="ThemePreference.Dark"/> is the member's own. The file store sets it on every save: a
    /// file without it was written when dark was the default, so its dark cannot be told from a choice.
    /// </summary>
    public bool IsThemeChosen { get; init; }

    /// <summary>Whether to tint the timeline background subtly per conversation.</summary>
    public bool UseConversationTintBackground { get; init; }

    /// <summary>Whether desktop/in-app message notifications are enabled.</summary>
    public bool EnableNotifications { get; init; } = true;

    /// <summary>
    /// Whether a notification of the operating system leaves out the text of the message; the sender is always named.
    /// Stored as the exception: a file written before it existed reads as <see langword="false"/>.
    /// </summary>
    public bool HideMessageInNotification { get; init; }

    /// <summary>Whether incoming message notification sounds are enabled.</summary>
    public bool EnableNotificationSound { get; init; } = true;

    /// <summary>When <see langword="true"/>, Enter sends; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    public bool SendOnEnter { get; init; } = true;

    /// <summary>Whether unsent drafts are automatically saved and restored per room.</summary>
    public bool AutoRestoreDrafts { get; init; } = true;

    /// <summary>Quick search shortcut uses Ctrl modifier.</summary>
    public bool QuickSearchCtrl { get; init; } = true;

    /// <summary>Quick search shortcut uses Alt modifier.</summary>
    public bool QuickSearchAlt { get; init; }

    /// <summary>Quick search shortcut uses Shift modifier.</summary>
    public bool QuickSearchShift { get; init; }

    /// <summary>Quick search shortcut primary key.</summary>
    public string QuickSearchKey { get; init; } = "K";

    /// <summary>Capture-with-window shortcut uses Ctrl modifier.</summary>
    public bool CaptureWindowCtrl { get; init; } = true;

    /// <summary>Capture-with-window shortcut uses Alt modifier.</summary>
    public bool CaptureWindowAlt { get; init; } = true;

    /// <summary>Capture-with-window shortcut uses Shift modifier.</summary>
    public bool CaptureWindowShift { get; init; }

    /// <summary>Capture-with-window shortcut primary key.</summary>
    public string CaptureWindowKey { get; init; } = "S";

    /// <summary>Capture-without-window shortcut uses Ctrl modifier.</summary>
    public bool CaptureCleanCtrl { get; init; } = true;

    /// <summary>Capture-without-window shortcut uses Alt modifier.</summary>
    public bool CaptureCleanAlt { get; init; } = true;

    /// <summary>Capture-without-window shortcut uses Shift modifier.</summary>
    public bool CaptureCleanShift { get; init; }

    /// <summary>Capture-without-window shortcut primary key.</summary>
    public string CaptureCleanKey { get; init; } = "A";

    /// <summary>Whether to suggest links copied to the clipboard.</summary>
    public bool SuggestClipboardLinks { get; init; }

    /// <summary>Whether to show <c>@</c> member mention suggestions in the composer.</summary>
    public bool EnableMentionSuggestions { get; init; } = true;

    /// <summary>Whether to show <c>/</c> quick-reply suggestions in omnichannel rooms.</summary>
    public bool EnableQuickReplySuggestions { get; init; } = true;

    /// <summary>Whether to convert common emoticons such as <c>&lt;3</c> and <c>:)</c> on send.</summary>
    public bool EnableEmojiShortcuts { get; init; } = true;

    /// <summary>Remembered server host when <see cref="RememberLastSignIn"/> is enabled.</summary>
    public string LastServerHost { get; init; } = string.Empty;

    /// <summary>Remembered organization slug when <see cref="RememberLastSignIn"/> is enabled.</summary>
    public string LastOrganizationSlug { get; init; } = string.Empty;

    /// <summary>Remembered account email when <see cref="RememberLastSignIn"/> is enabled.</summary>
    public string LastEmail { get; init; } = string.Empty;

    /// <summary>
    /// Scope key of the account shown last, so that it is the first one restored; empty when none. It is kept whatever
    /// <see cref="RememberLastSignIn"/> says: it only orders accounts that are stored anyway.
    /// </summary>
    public string LastShownScopeKey { get; init; } = string.Empty;

    /// <summary>
    /// Per scope key, whether the customers section was last shown as a board rather than a list. An entry goes when
    /// that account is signed out.
    /// </summary>
    public IReadOnlyDictionary<string, bool> CustomerBoardChoices
    {
        get;

        // The source-generated reader hands an absent property null, not the initializer.
        init => field = value ?? new Dictionary<string, bool>();
    } = new Dictionary<string, bool>();

    /// <summary>
    /// The scope keys whose customers section was last shown as the list of all customers. An entry goes when that
    /// account is signed out.
    /// </summary>
    public IReadOnlyDictionary<string, bool> CustomerBookChoices
    {
        get;

        // The source-generated reader hands an absent property null, not the initializer.
        init => field = value ?? new Dictionary<string, bool>();
    } = new Dictionary<string, bool>();

    /// <summary>
    /// Per scope key, the pipeline the customers section shows. Ids only; an entry goes when that account is signed out.
    /// </summary>
    public IReadOnlyDictionary<string, Guid> CustomerPipelineChoices
    {
        get;

        // The source-generated reader hands an absent property null, not the initializer.
        init => field = value ?? new Dictionary<string, Guid>();
    } = new Dictionary<string, Guid>();

    /// <summary>
    /// The scope keys whose list of customers shows the one pipeline rather than all of them. An entry goes when that
    /// account is signed out.
    /// </summary>
    public IReadOnlyDictionary<string, bool> CustomerListOnePipelineChoices
    {
        get;

        // The source-generated reader hands an absent property null, not the initializer.
        init => field = value ?? new Dictionary<string, bool>();
    } = new Dictionary<string, bool>();
}
