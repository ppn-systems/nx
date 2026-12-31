// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Threading;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.Components.Views.Customers.Record;

/// <summary>The sales care card of the open customer.</summary>
public partial class CustomerCareCardView : UserControl
{
    private const double FlyoutWidth = 300;

    /// <summary>Initializes a new <see cref="CustomerCareCardView"/>.</summary>
    public CustomerCareCardView()
    {
        this.InitializeComponent();
        this.CareTaskPopup.Opened += this.PlaceTaskForm;
        this.CarePipelineButton.Click += (_, _) => this.ShowPipelineMenu(
            this.CarePipelineButton, static care => care.PipelineTargets, static care => care.ChangePipelineCommand);
        this.CareOpenPipelineButton.Click += (_, _) => this.ShowPipelineMenu(
            this.CareOpenPipelineButton, static care => care.OpenTargets, static care => care.ChooseOpenPipelineCommand);
        AmountBoxBehavior.Attach(this.CareNeedAmountBox, this.RefuseAmount);
        AmountBoxBehavior.Attach(this.CareWonAmountBox, this.RefuseAmount);

        // The editor opens with the caret in the need, and a picked suggestion goes back to its field.
        this.CareEditNeedButton.Click += (_, _) => PutCaret(this.CareNeedBox);
        this.CareAddNeedButton.Click += (_, _) => PutCaret(this.CareNeedBox);
        // On a phone the next task is the first thing of the card.
        this.CareRoot.Classes.CollectionChanged += (_, _) => this.PlaceTask();
        this.CareTaskRow.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                this.PlaceTask();
            }
        };
        this.CareNeedSuggestions.AddHandler(Button.ClickEvent, (_, _) => PutCaret(this.CareNeedAmountBox));
        this.CareWonSuggestions.AddHandler(Button.ClickEvent, (_, _) => PutCaret(this.CareWonAmountBox));
    }

    /// <summary>The menu last opened to name a pipeline.</summary>
    public ContextMenu? PipelineMenu { get; private set; }

    // Under the notice on a phone with a task to do; else under the deal, where the desktop has it.
    private void PlaceTask()
    {
        Avalonia.Controls.Controls body = this.CareContent.Children;
        bool first = this.CareRoot.Classes.Contains("touch") && this.CareTaskRow.IsVisible;
        Control after = first ? this.CareNotice : this.CareOpenPipelineButton;
        int at = body.IndexOf(this.CareTaskAnchor);
        int to = body.IndexOf(after) + 1;
        if (at != to && !(at >= 0 && at == to - 1))
        {
            body.Move(at, at < to ? to - 1 : to);
        }
    }

    private void ShowPipelineMenu(
        Control anchor,
        Func<CustomerCareViewModel, IEnumerable<CustomerPipelineTarget>> targets,
        Func<CustomerCareViewModel, ICommand> command)
    {
        if (this.DataContext is not WorkspaceViewModel { CustomerCare: { } care })
        {
            return;
        }

        List<MenuItem> entries = [.. targets(care).Select(t => new MenuItem
        {
            Header = PipelineMenus.Text(t.Name),
            Command = command(care),
            CommandParameter = t,
        })];
        if (entries.Count > 0)
        {
            this.PipelineMenu = PipelineMenus.Open(anchor, entries, this.PipelineMenu);
        }
    }

    // Posted: the field is shown, or takes the picked amount, only after the click has run its command.
    private static void PutCaret(TextBox box) => Dispatcher.UIThread.Post(
        () =>
        {
            _ = box.Focus();
            box.CaretIndex = box.Text?.Length ?? 0;
        },
        DispatcherPriority.Loaded);

    private void RefuseAmount() => (this.DataContext as WorkspaceViewModel)?.CustomerCare.RefuseAmount();

    // On the phone the form is a sheet at the bottom of the screen; on the desktop it hangs below the task row.
    private void PlaceTaskForm(object? sender, EventArgs e)
    {
        if (this.CareTaskPopup.Child is not CustomerTaskFormView form
            || form.FindControl<Border>("TaskFormRoot") is not { } root
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        bool sheet = this.DataContext is WorkspaceViewModel { Navigation.IsCompactLayout: true };
        root.Width = sheet ? top.ClientSize.Width - (root.Margin.Left + root.Margin.Right) : FlyoutWidth;
        root.MaxHeight = top.ClientSize.Height * 0.85;
        this.CareTaskPopup.PlacementTarget = sheet ? top : this.CareTaskAnchor;
        this.CareTaskPopup.Placement = sheet ? PlacementMode.AnchorAndGravity : PlacementMode.Bottom;
        this.CareTaskPopup.PlacementAnchor = sheet ? PopupAnchor.Bottom : PopupAnchor.None;
        this.CareTaskPopup.PlacementGravity = sheet ? PopupGravity.Top : PopupGravity.None;
    }
}
