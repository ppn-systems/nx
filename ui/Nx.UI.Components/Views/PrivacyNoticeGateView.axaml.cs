// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace Nx.UI.Components.Views;

/// <summary>Full-window blocking privacy notice gate; it has no close button and ignores <c>Escape</c>.</summary>
public sealed partial class PrivacyNoticeGateView : UserControl
{
    /// <summary>Initializes a new <see cref="PrivacyNoticeGateView"/>.</summary>
    public PrivacyNoticeGateView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
