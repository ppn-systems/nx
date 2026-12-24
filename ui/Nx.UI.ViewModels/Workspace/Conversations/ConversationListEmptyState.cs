// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>What the sidebar says when it has no conversation to show; one value at a time.</summary>
public enum ConversationListEmptyState
{
    /// <summary>The list has something to show, or has nothing to say.</summary>
    None,

    /// <summary>The first load runs and nothing is stored.</summary>
    Loading,

    /// <summary>The first load got no answer and nothing is stored.</summary>
    LoadFailed,

    /// <summary>A filter, tab or label hides every conversation.</summary>
    NothingMatches,

    /// <summary>The only conversations of the section are hidden ones.</summary>
    AllHidden,

    /// <summary>Internal chat has no conversation.</summary>
    NoChats,

    /// <summary>The customer inbox has no conversation and the member may read it.</summary>
    NoCustomerMessages,
}
