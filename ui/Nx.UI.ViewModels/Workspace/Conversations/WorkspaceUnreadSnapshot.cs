// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Conversations;

internal readonly record struct WorkspaceUnreadSnapshot(
    int InternalUnreadTotal,
    int OmnichannelUnreadTotal,
    int ScopePriorityBadgeCount,
    bool ScopeHasPlainUnread,
    int StrangerRoomCount = 0,
    int StrangerUnreadTotal = 0,
    DateTimeOffset? LatestStrangerActivityAtUtc = null);
