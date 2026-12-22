// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Details;

/// <summary>Header of an expandable section: its title and a caret that shows whether the section is open.</summary>
public sealed partial class SectionHeaderButton : Button
{
    /// <summary>Defines the <see cref="Title"/> property.</summary>
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SectionHeaderButton, string?>(nameof(Title));

    /// <summary>Defines the <see cref="IsExpanded"/> property.</summary>
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<SectionHeaderButton, bool>(nameof(IsExpanded));

    /// <summary>Initializes a new <see cref="SectionHeaderButton"/>.</summary>
    public SectionHeaderButton() => this.InitializeComponent();

    /// <summary>The section title.</summary>
    public string? Title
    {
        get => this.GetValue(TitleProperty);
        set => this.SetValue(TitleProperty, value);
    }

    /// <summary>Whether the section below is shown.</summary>
    public bool IsExpanded
    {
        get => this.GetValue(IsExpandedProperty);
        set => this.SetValue(IsExpandedProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);
}
