// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>
/// A dialog over other content: the scrim, a card in its middle, a title row with a close button, the content and, under
/// a line, the footer. The scrim is the root of the dialog for <see cref="Behaviors.DialogBehavior"/>. A command that
/// Enter confirms is set on the part of the content that holds the inputs.
/// </summary>
public sealed partial class DialogFrame : ContentControl
{
    /// <summary>Defines the <see cref="Title"/> property.</summary>
    public static readonly StyledProperty<object?> TitleProperty =
        AvaloniaProperty.Register<DialogFrame, object?>(nameof(Title));

    /// <summary>Defines the <see cref="Close"/> property.</summary>
    public static readonly StyledProperty<ICommand?> CloseProperty =
        AvaloniaProperty.Register<DialogFrame, ICommand?>(nameof(Close));

    /// <summary>Defines the <see cref="CloseName"/> property.</summary>
    public static readonly StyledProperty<string?> CloseNameProperty =
        AvaloniaProperty.Register<DialogFrame, string?>(nameof(CloseName));

    /// <summary>Defines the <see cref="CardMaxWidth"/> property.</summary>
    public static readonly StyledProperty<double> CardMaxWidthProperty =
        AvaloniaProperty.Register<DialogFrame, double>(nameof(CardMaxWidth), double.PositiveInfinity);

    /// <summary>Defines the <see cref="Footer"/> property.</summary>
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<DialogFrame, object?>(nameof(Footer));

    /// <summary>Defines the <see cref="CloseOnTapBeside"/> property.</summary>
    public static readonly StyledProperty<bool> CloseOnTapBesideProperty =
        AvaloniaProperty.Register<DialogFrame, bool>(nameof(CloseOnTapBeside));

    /// <summary>Initializes a new <see cref="DialogFrame"/>.</summary>
    public DialogFrame() => this.InitializeComponent();

    /// <summary>The heading of the card: its words, or a control that shows them, such as with an icon before them.</summary>
    public object? Title
    {
        get => this.GetValue(TitleProperty);
        set => this.SetValue(TitleProperty, value);
    }

    /// <summary>Run by the close button, Escape and the back button.</summary>
    public ICommand? Close
    {
        get => this.GetValue(CloseProperty);
        set => this.SetValue(CloseProperty, value);
    }

    /// <summary>What a screen reader calls the close button.</summary>
    public string? CloseName
    {
        get => this.GetValue(CloseNameProperty);
        set => this.SetValue(CloseNameProperty, value);
    }

    /// <summary>The widest the card gets. The control itself covers all there is, so this is not its width.</summary>
    public double CardMaxWidth
    {
        get => this.GetValue(CardMaxWidthProperty);
        set => this.SetValue(CardMaxWidthProperty, value);
    }

    /// <summary>What stands under the content, such as the buttons. Without it there is no line and no room for it.</summary>
    public object? Footer
    {
        get => this.GetValue(FooterProperty);
        set => this.SetValue(FooterProperty, value);
    }

    /// <summary>Whether a tap on the scrim, beside the card, runs <see cref="Close"/>.</summary>
    public bool CloseOnTapBeside
    {
        get => this.GetValue(CloseOnTapBesideProperty);
        set => this.SetValue(CloseOnTapBesideProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        // The footer is a child like the content, so that it has the view model of the view.
        if (change.Property == FooterProperty)
        {
            if (change.OldValue is Control old)
            {
                _ = this.LogicalChildren.Remove(old);
            }

            if (change.NewValue is Control footer)
            {
                this.LogicalChildren.Add(footer);
            }
        }
    }
}
