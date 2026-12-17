// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace;

internal readonly record struct WorkspaceUnreadSnapshot(
    int InternalUnreadTotal,
    int OmnichannelUnreadTotal,
    int ScopePriorityBadgeCount,
    bool ScopeHasPlainUnread);
