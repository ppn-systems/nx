// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What the shell needs to word a notification of a room.</summary>
public sealed partial class WorkspaceViewModel
{
    // A room the list does not have counts as internal.
    internal bool IsCustomerRoom(Guid roomId) => _cache.FindRoom(roomId)?.Section == WorkspaceSection.Omnichannel;
}
