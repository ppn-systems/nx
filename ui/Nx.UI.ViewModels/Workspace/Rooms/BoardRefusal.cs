// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>What to say when the server refuses to add a board item.</summary>
internal static class BoardRefusal
{
    internal static string Text(LocalizationService localization, OpStatus status)
        => status switch
        {
            OpStatus.Conflict => localization.Format("BoardFullFormat", ComposerLimits.BoardItemsPerRoom),
            OpStatus.Forbidden or OpStatus.Unauthorized => localization.OmnichannelErrorNoPermission,
            OpStatus.RateLimited => localization.RateLimitedNotice,
            OpStatus.Ok or OpStatus.NotFound or OpStatus.Invalid or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale or _ => localization.ActionFailedNotice,
        };
}
