// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Controls;

/// <summary>
/// A part that belongs to the pointer: a row of <see cref="Buttons"/> square buttons that is created only when
/// somebody reaches for it. Until then it holds exactly the room the buttons take, so nothing moves when they come,
/// and it stands in their place in the tab order: focus that arrives builds them and goes on into them.
/// </summary>
public sealed class PointerPart : LazyPart
{
    /// <summary>Identifies the <see cref="Buttons"/> styled property.</summary>
    public static readonly StyledProperty<int> ButtonsProperty = AvaloniaProperty.Register<PointerPart, int>(nameof(Buttons), 1);

    static PointerPart() => AffectsMeasure<PointerPart>(ButtonsProperty);

    /// <summary>How many buttons the part holds.</summary>
    public int Buttons
    {
        get => this.GetValue(ButtonsProperty);
        set => this.SetValue(ButtonsProperty, value);
    }

    /// <summary>Width and height of one button.</summary>
    public double ButtonSize { get; set; }

    /// <summary>Space between two buttons.</summary>
    public double Gap { get; set; }

    /// <summary>Creates the buttons when the row has them; returns the part's content.</summary>
    public Control? Reach()
    {
        if (this.IsShown && this.Child is null)
        {
            this.Build();
            this.Focusable = false;
            this.InvalidateMeasure();
        }

        return this.Child;
    }

    /// <inheritdoc />
    protected override void OnShownChanged()
    {
        if (!this.IsShown)
        {
            this.Child = null;
        }

        this.Focusable = this.IsShown && this.Child is null;
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
        => this.Child is null
            ? new Size((this.Buttons * this.ButtonSize) + ((this.Buttons - 1) * this.Gap), this.ButtonSize)
            : base.MeasureOverride(availableSize);

    /// <inheritdoc />
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnGotFocus(e);
        if (!ReferenceEquals(e.Source, this) || this.Reach() is not { } content)
        {
            return;
        }

        // Built just now, it has no insides to give the focus to until it is laid out.
        this.UpdateLayout();
        InputElement[] inside = [.. content.GetSelfAndVisualDescendants().OfType<InputElement>()
            .Where(static i => i is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true })];
        // Shift+Tab comes from behind and lands on the last one.
        InputElement? target = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? inside.LastOrDefault() : inside.FirstOrDefault();
        _ = target?.Focus(e.NavigationMethod, e.KeyModifiers);
    }
}
