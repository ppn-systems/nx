// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Models;

/// <summary>Describes the privacy notice text shipped with this app build.</summary>
public static class PrivacyNoticeContent
{
    /// <summary>
    /// Version of the notice text shipped in <c>Strings*.resx</c>. Bump together with <c>PrivacyNoticePolicy.CurrentVersion</c>
    /// on the server and the portal text; a bump makes every member acknowledge again.
    /// </summary>
    public const int CurrentVersion = 1;
}
