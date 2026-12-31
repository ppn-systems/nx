// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Controls.Messages;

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

/// <summary>
/// The frame of a preview. With <see cref="IsFixed"/> it has one shape, 4:3, whatever it holds: a picture of unknown
/// size is fitted inside it, whole, and the row does not change its height when it arrives.
/// </summary>
public sealed class PictureTile : Border
{
    /// <summary>Identifies the <see cref="IsFixed"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsFixedProperty =
        AvaloniaProperty.Register<PictureTile, bool>(nameof(IsFixed));

    // No taller than a picture of known size may be.
    private const double TileWidth = 280;
    private const double Shape = 0.75;

    static PictureTile() => AffectsMeasure<PictureTile>(IsFixedProperty);

    /// <summary>True when the frame has its fixed shape.</summary>
    public bool IsFixed
    {
        get => this.GetValue(IsFixedProperty);
        set => this.SetValue(IsFixedProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsFixedProperty)
        {
            // A card wider than the tile leaves the tile its shape.
            this.HorizontalAlignment = this.IsFixed ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!this.IsFixed)
        {
            return base.MeasureOverride(availableSize);
        }

        double width = Math.Min(TileWidth, availableSize.Width);
        Size size = new(width, width * Shape);
        this.Child?.Measure(size);
        return size;
    }
}
