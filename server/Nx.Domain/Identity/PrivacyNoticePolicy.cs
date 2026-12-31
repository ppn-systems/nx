// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Identity;

/// <summary>Server-side constants for the built-in privacy notice.</summary>
public static class PrivacyNoticePolicy
{
    /// <summary>
    /// Bump together with the notice text in the portal and Avalonia resx, <c>PrivacyNoticeContent.CurrentVersion</c> and
    /// the portal's <c>PrivacyNoticeText.Version</c>; a bump makes every member acknowledge again. 2: the picture library.
    /// </summary>
    public const int CurrentVersion = 2;
}
