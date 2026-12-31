// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>
/// Base ViewModel for typed items rendered inside the virtualized conversation timeline.
/// </summary>
public abstract partial class TimelineEntryViewModel : ObservableObject
{
    // Identifies the slot of a row across rebuilds: the message id, or what a separator stands for.
    internal object RowKey { get; init; } = new();
}
