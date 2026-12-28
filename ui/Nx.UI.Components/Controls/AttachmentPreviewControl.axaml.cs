// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Reusable attachment preview card supporting auto-loaded and on-demand previews in incoming and outgoing bubbles.
/// </summary>
public sealed partial class AttachmentPreviewControl : UserControl
{
    private Rect _viewport;
    private MessageEntryViewModel? _onScreen;

    /// <summary>Initializes a new <see cref="AttachmentPreviewControl"/>.</summary>
    public AttachmentPreviewControl()
    {
        this.InitializeComponent();
        this.EffectiveViewportChanged += this.OnEffectiveViewportChanged;
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        this.TellRow();
    }

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        this.TellRow();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _viewport = default;
        this.TellRow();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        _viewport = e.EffectiveViewport;
        this.TellRow();
    }

    // The row hears when its picture is where the member can see it: only then are its bytes kept, or read again.
    private void TellRow()
    {
        MessageEntryViewModel? row = _viewport.Intersects(new Rect(this.Bounds.Size)) && this.DataContext is MessageEntryViewModel { IsImageAttachment: true } shown
            ? shown
            : null;
        if (ReferenceEquals(row, _onScreen))
        {
            return;
        }

        _onScreen?.ShowPictureOnScreen(false);
        _onScreen = row;
        row?.ShowPictureOnScreen(true);
    }
}
