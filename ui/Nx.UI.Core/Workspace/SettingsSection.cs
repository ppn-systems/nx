// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Workspace;

/// <summary>
/// Categories in the multi-section Settings dialog.
/// </summary>
public enum SettingsSection
{
    /// <summary>General language and startup preferences.</summary>
    General = 0,

    /// <summary>Signed-in account and session security.</summary>
    AccountSecurity = 1,

    /// <summary>Read receipts and typing indicator privacy.</summary>
    Privacy = 2,

    /// <summary>Cross-device conversation sync and media preload.</summary>
    Sync = 3,

    /// <summary>Local device storage usage and cache cleanup.</summary>
    Storage = 4,

    /// <summary>Light, Dark, System theme and chat background.</summary>
    Theme = 5,

    /// <summary>Desktop notification banner and sound preferences.</summary>
    Notification = 6,

    /// <summary>Composer send-key and draft restoration behavior.</summary>
    Message = 7,

    /// <summary>Keyboard shortcuts and typing helpers.</summary>
    Utilities = 8,

    /// <summary>The organization's running announcements.</summary>
    Announcements = 9,

    /// <summary>Measures how smooth the app runs.</summary>
    Performance = 10,
}
