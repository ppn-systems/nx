// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.Components.Views.Customers.Record;

/// <summary>The form of a customer's next task: a flyout on the desktop, a sheet on the phone.</summary>
public partial class CustomerTaskFormView : UserControl
{
    /// <summary>The task being made.</summary>
    public static readonly StyledProperty<CustomerTaskFormViewModel?> FormProperty =
        AvaloniaProperty.Register<CustomerTaskFormView, CustomerTaskFormViewModel?>(nameof(Form));

    /// <summary>What the screen around the form has to say about a save.</summary>
    public static readonly StyledProperty<string?> NoticeProperty =
        AvaloniaProperty.Register<CustomerTaskFormView, string?>(nameof(Notice));

    /// <summary>Initializes a new <see cref="CustomerTaskFormView"/>.</summary>
    public CustomerTaskFormView() => this.InitializeComponent();

    /// <summary>The task being made.</summary>
    public CustomerTaskFormViewModel? Form
    {
        get => this.GetValue(FormProperty);
        set => this.SetValue(FormProperty, value);
    }

    /// <summary>What the screen around the form has to say about a save.</summary>
    public string? Notice
    {
        get => this.GetValue(NoticeProperty);
        set => this.SetValue(NoticeProperty, value);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.Escape && !e.Handled && this.Form is { } form)
        {
            form.DismissCommand.Execute(null);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }
}
