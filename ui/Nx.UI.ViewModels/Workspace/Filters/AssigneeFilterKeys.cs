// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Filters;

/// <summary>The keys of the words a list shows in its filter of who is in charge.</summary>
internal sealed record AssigneeFilterKeys(
    string Title,
    string Anyone,
    string Me,
    string Nobody,
    string Member,
    string SearchHint,
    string SearchName);
