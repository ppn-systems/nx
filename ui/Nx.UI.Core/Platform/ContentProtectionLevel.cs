// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Platform;

/// <summary>How strongly a platform can keep a window out of screenshots and screen recordings.</summary>
public enum ContentProtectionLevel
{
    /// <summary>Nothing can be done on this platform.</summary>
    Unsupported = 0,

    /// <summary>Best effort that some capture paths bypass (macOS legacy capture only, iOS screen recording cover).</summary>
    Partial = 1,

    /// <summary>The OS excludes the window from capture (Windows display affinity, Android secure window).</summary>
    Enforced = 2,
}
