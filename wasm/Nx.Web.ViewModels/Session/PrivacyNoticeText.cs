// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>Describes the privacy notice text shipped with this build of the portal.</summary>
public static class PrivacyNoticeText
{
    /// <summary>
    /// Version of the notice text in the portal's <c>Strings*.resx</c>. Bump together with
    /// <c>PrivacyNoticePolicy.CurrentVersion</c> on the server and the app's <c>PrivacyNoticeContent.CurrentVersion</c>.
    /// </summary>
    public const int CurrentVersion = 1;
}
