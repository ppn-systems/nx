// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>One internal note between agents.</summary>
public sealed partial class InternalNoteMessageRow : Border
{
    /// <summary>Initializes a new <see cref="InternalNoteMessageRow"/>.</summary>
    public InternalNoteMessageRow() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Border);
}
