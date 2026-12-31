// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>Hover badge that reacts to a message with a thumbs-up.</summary>
public sealed partial class QuickReactButton : Button
{
    /// <summary>Initializes a new <see cref="QuickReactButton"/>.</summary>
    public QuickReactButton() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);
}
