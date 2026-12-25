// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views;

/// <summary>Own receive status and, for supervisors, the live team availability list.</summary>
public sealed partial class AgentStatusDialogView : UserControl
{
    /// <summary>Initializes a new <see cref="AgentStatusDialogView"/>.</summary>
    public AgentStatusDialogView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is WorkspaceViewModel workspace)
        {
            workspace.AgentStatus.CloseDialogCommand.Execute(null);
        }
    }
}
