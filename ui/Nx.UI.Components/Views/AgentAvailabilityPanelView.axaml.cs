// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views;

/// <summary>Own receive-status control and, for supervisors, the live team availability list.</summary>
public sealed partial class AgentAvailabilityPanelView : UserControl
{
    /// <summary>Initializes a new <see cref="AgentAvailabilityPanelView"/>.</summary>
    public AgentAvailabilityPanelView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (this.DataContext is WorkspaceViewModel workspace)
        {
            workspace.AgentStatus.StartCommand.Execute(null);
        }
    }
}
