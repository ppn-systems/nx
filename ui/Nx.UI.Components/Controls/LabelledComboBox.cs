// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>
/// A combo box over items that are not text. While it is closed, Avalonia tells a screen reader the choice by the
/// item's <c>ToString()</c>; this one tells it <see cref="SelectionName"/>.
/// </summary>
public sealed class LabelledComboBox : ComboBox
{
    /// <summary>Identifies the <see cref="SelectionName"/> styled property.</summary>
    public static readonly StyledProperty<string?> SelectionNameProperty = AvaloniaProperty.Register<LabelledComboBox, string?>(nameof(SelectionName));

    /// <summary>The words the box shows for what is chosen.</summary>
    public string? SelectionName
    {
        get => this.GetValue(SelectionNameProperty);
        set => this.SetValue(SelectionNameProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ComboBox);

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new LabelledComboBoxAutomationPeer(this);
}
