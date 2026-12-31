// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia.Controls;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Customers.Record;

/// <summary>The one line of sales care beside a conversation.</summary>
public partial class CustomerCareLineView : UserControl
{
    /// <summary>Creates the view.</summary>
    public CustomerCareLineView()
    {
        this.InitializeComponent();
        this.CareLinePipelineButton.Click += (_, _) => this.ShowPipelineMenu();
    }

    /// <summary>The menu last opened to move the deal to another pipeline.</summary>
    public ContextMenu? PipelineMenu { get; private set; }

    private void ShowPipelineMenu()
    {
        if (this.DataContext is WorkspaceViewModel { CustomerCare: { PipelineTargets.Count: > 0 } care })
        {
            this.PipelineMenu = PipelineMenus.Open(
                this.CareLinePipelineButton,
                [.. care.PipelineTargets.Select(t => new MenuItem
                {
                    Header = PipelineMenus.Text(t.Name),
                    Command = care.ChangePipelineCommand,
                    CommandParameter = t,
                })],
                this.PipelineMenu);
        }
    }
}
