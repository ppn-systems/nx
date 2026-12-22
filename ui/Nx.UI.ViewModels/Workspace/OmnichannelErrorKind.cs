// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What an omnichannel action was doing when the server refused it; picks the error line.</summary>
internal enum OmnichannelErrorKind
{
    General,
    QuickReply,
    Tag,
    Contact,
}
