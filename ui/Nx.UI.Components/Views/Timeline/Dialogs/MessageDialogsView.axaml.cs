// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

namespace Nx.UI.Components.Views.Timeline.Dialogs;

/// <summary>Edit and recall dialogs and the message action notice, laid over the conversation.</summary>
public sealed partial class MessageDialogsView : UserControl
{
    /// <summary>Initializes a new <see cref="MessageDialogsView"/>.</summary>
    public MessageDialogsView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
    }

    private MessageActionsViewModel? _actions;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _actions?.EditClosing -= this.CommitComposition;
        _actions = (this.DataContext as WorkspaceViewModel)?.MessageTimeline.MessageActions;
        _actions?.EditClosing += this.CommitComposition;
    }

    // The word being composed becomes part of the edit text before the dialog is removed.
    private void CommitComposition()
    {
        // The input exists once the edit dialog was opened, which is before it can close.
        if (EditPart.Child?.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault() is { } input)
        {
            _ = ComposerKeyboardBehavior.CommitComposition(input, this);
        }
    }
}
