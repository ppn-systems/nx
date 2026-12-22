// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>Search box plus searchable Sender picker, Type, Time and custom date range filters of one media storage tab.</summary>
public sealed partial class SharedMediaFilterBar : UserControl
{
    /// <summary>Identifies the <see cref="Placeholder"/> styled property.</summary>
    public static readonly StyledProperty<string> PlaceholderProperty =
        AvaloniaProperty.Register<SharedMediaFilterBar, string>(nameof(Placeholder), string.Empty);

    /// <summary>Identifies the <see cref="ClearFiltersText"/> styled property.</summary>
    public static readonly StyledProperty<string> ClearFiltersTextProperty =
        AvaloniaProperty.Register<SharedMediaFilterBar, string>(nameof(ClearFiltersText), string.Empty);

    /// <summary>Identifies the <see cref="SenderLabel"/> styled property.</summary>
    public static readonly StyledProperty<string> SenderLabelProperty =
        AvaloniaProperty.Register<SharedMediaFilterBar, string>(nameof(SenderLabel), string.Empty);

    /// <summary>Identifies the <see cref="TimeLabel"/> styled property.</summary>
    public static readonly StyledProperty<string> TimeLabelProperty =
        AvaloniaProperty.Register<SharedMediaFilterBar, string>(nameof(TimeLabel), string.Empty);

    /// <summary>Initializes a new <see cref="SharedMediaFilterBar"/>.</summary>
    public SharedMediaFilterBar() => this.InitializeComponent();

    private void OnSenderRowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        MediaStorageSenderFilter.Flyout?.Hide();
    }

    /// <summary>Localized search box placeholder (also its accessible name).</summary>
    public string Placeholder
    {
        get => this.GetValue(PlaceholderProperty);
        set => this.SetValue(PlaceholderProperty, value);
    }

    /// <summary>Localized label of the clear-filters button.</summary>
    public string ClearFiltersText
    {
        get => this.GetValue(ClearFiltersTextProperty);
        set => this.SetValue(ClearFiltersTextProperty, value);
    }

    /// <summary>Localized accessible name of the Sender filter.</summary>
    public string SenderLabel
    {
        get => this.GetValue(SenderLabelProperty);
        set => this.SetValue(SenderLabelProperty, value);
    }

    /// <summary>Localized accessible name of the Time filter.</summary>
    public string TimeLabel
    {
        get => this.GetValue(TimeLabelProperty);
        set => this.SetValue(TimeLabelProperty, value);
    }
}
