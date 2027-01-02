// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>A notice over the screen that stays until it is closed: one sentence and a close button.</summary>
public sealed partial class NoticeBanner : Border
{
    /// <summary>Defines the <see cref="Text"/> property.</summary>
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<NoticeBanner, string?>(nameof(Text));

    /// <summary>Defines the <see cref="CloseName"/> property.</summary>
    public static readonly StyledProperty<string?> CloseNameProperty =
        AvaloniaProperty.Register<NoticeBanner, string?>(nameof(CloseName));

    /// <summary>Defines the <see cref="CloseCommand"/> property.</summary>
    public static readonly StyledProperty<ICommand?> CloseCommandProperty =
        AvaloniaProperty.Register<NoticeBanner, ICommand?>(nameof(CloseCommand));

    /// <summary>Initializes a new <see cref="NoticeBanner"/>.</summary>
    public NoticeBanner() => this.InitializeComponent();

    /// <summary>The sentence shown.</summary>
    public string? Text
    {
        get => this.GetValue(TextProperty);
        set => this.SetValue(TextProperty, value);
    }

    /// <summary>What a screen reader calls the close button.</summary>
    public string? CloseName
    {
        get => this.GetValue(CloseNameProperty);
        set => this.SetValue(CloseNameProperty, value);
    }

    /// <summary>Run by the close button.</summary>
    public ICommand? CloseCommand
    {
        get => this.GetValue(CloseCommandProperty);
        set => this.SetValue(CloseCommandProperty, value);
    }
}
