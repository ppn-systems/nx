// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Conversations;

// Whether the server has answered for the room list since the workspace was opened.
internal enum FirstLoadState
{
    Running,
    Answered,
    Failed,
}
