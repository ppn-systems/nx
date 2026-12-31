// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// What a tab of the contacts shows before their first answer: that they load, or that they could not be read, with a
/// button to read them again. It takes no room while it has nothing to say.
/// </summary>
public sealed partial class ContactsLoadStateView : UserControl
{
    /// <summary>Identifies the <see cref="IsLoading"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsLoadingProperty =
        AvaloniaProperty.Register<ContactsLoadStateView, bool>(nameof(IsLoading));

    /// <summary>Identifies the <see cref="IsFailed"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsFailedProperty =
        AvaloniaProperty.Register<ContactsLoadStateView, bool>(nameof(IsFailed));

    /// <summary>Identifies the <see cref="IsSkeleton"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsSkeletonProperty =
        AvaloniaProperty.Register<ContactsLoadStateView, bool>(nameof(IsSkeleton));

    /// <summary>Identifies the <see cref="IsQuiet"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsQuietProperty =
        AvaloniaProperty.Register<ContactsLoadStateView, bool>(nameof(IsQuiet));

    /// <summary>Initializes a new <see cref="ContactsLoadStateView"/>.</summary>
    public ContactsLoadStateView()
    {
        this.IsVisible = false;
        this.InitializeComponent();
    }

    /// <summary>True while the tab waits for the first answer and may show it.</summary>
    public bool IsLoading
    {
        get => this.GetValue(IsLoadingProperty);
        set => this.SetValue(IsLoadingProperty, value);
    }

    /// <summary>True when the contacts could not be read.</summary>
    public bool IsFailed
    {
        get => this.GetValue(IsFailedProperty);
        set => this.SetValue(IsFailedProperty, value);
    }

    /// <summary>True for a list of rows, which shows blocks; otherwise a line of text says that it loads.</summary>
    public bool IsSkeleton
    {
        get => this.GetValue(IsSkeletonProperty);
        set => this.SetValue(IsSkeletonProperty, value);
    }

    /// <summary>True for a second line of the same wait, which a screen reader is not told again.</summary>
    public bool IsQuiet
    {
        get => this.GetValue(IsQuietProperty);
        set => this.SetValue(IsQuietProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsLoadingProperty || change.Property == IsFailedProperty)
        {
            this.IsVisible = this.IsLoading || this.IsFailed;
        }
    }
}
