// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nx.UI.Components.Controls;

/// <summary>What the blocks of <see cref="SkeletonRows"/> stand for.</summary>
public enum SkeletonKind
{
    /// <summary>Rows of the conversation list, from the top.</summary>
    ChatRows,

    /// <summary>Message bubbles, up from the bottom.</summary>
    MessageBubbles,
}

/// <summary>
/// Grey blocks where rows will stand, while they are loaded. It is drawn in one pass and has no child and no
/// animation: something that moves would keep the frame loop running, and cost battery, for as long as a wait takes.
/// It takes no pointer input and a screen reader does not see it.
/// </summary>
public sealed class SkeletonRows : Control
{
    /// <summary>Identifies the <see cref="Kind"/> styled property.</summary>
    public static readonly StyledProperty<SkeletonKind> KindProperty =
        AvaloniaProperty.Register<SkeletonRows, SkeletonKind>(nameof(Kind));

    /// <summary>Identifies the <see cref="IsTouch"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsTouchProperty =
        AvaloniaProperty.Register<SkeletonRows, bool>(nameof(IsTouch));

    /// <summary>Identifies the <see cref="Fill"/> styled property.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<SkeletonRows, IBrush?>(nameof(Fill));

    // The height of one row of the list with the gap to the next, and the picture in it.
    private const double ChatPitch = 64;
    private const double ChatPitchTouch = 74;
    private const double Avatar = 44;
    private const double AvatarTouch = 48;

    // The height of a message of one line.
    private const double MessagePitch = 46;
    private const double MessagePitchTouch = 48;

    private static readonly double[] s_titles = [0.45, 0.6, 0.35, 0.5];
    private static readonly double[] s_previews = [0.75, 0.55, 0.85, 0.65];
    private static readonly double[] s_bubbles = [0.55, 0.38, 0.62, 0.3, 0.48];
    private static readonly bool[] s_own = [false, true, false, false, true];

    static SkeletonRows() => AffectsRender<SkeletonRows>(KindProperty, IsTouchProperty, FillProperty);

    /// <summary>Initializes a new <see cref="SkeletonRows"/>.</summary>
    public SkeletonRows()
    {
        this.IsHitTestVisible = false;
        this.ClipToBounds = true;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
    }

    /// <summary>What the blocks stand for.</summary>
    public SkeletonKind Kind
    {
        get => this.GetValue(KindProperty);
        set => this.SetValue(KindProperty, value);
    }

    /// <summary>True for the sizes of a phone.</summary>
    public bool IsTouch
    {
        get => this.GetValue(IsTouchProperty);
        set => this.SetValue(IsTouchProperty, value);
    }

    /// <summary>The colour of the blocks.</summary>
    public IBrush? Fill
    {
        get => this.GetValue(FillProperty);
        set => this.SetValue(FillProperty, value);
    }

    /// <summary>How far apart two rows start.</summary>
    public double Pitch => this.Kind == SkeletonKind.ChatRows
        ? (this.IsTouch ? ChatPitchTouch : ChatPitch)
        : (this.IsTouch ? MessagePitchTouch : MessagePitch);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (this.Fill is not { } fill)
        {
            return;
        }

        if (this.Kind == SkeletonKind.ChatRows)
        {
            this.DrawChatRows(context, fill);
        }
        else if (this.Kind == SkeletonKind.MessageBubbles)
        {
            this.DrawBubbles(context, fill);
        }
    }

    private void DrawChatRows(DrawingContext context, IBrush fill)
    {
        double pitch = this.Pitch;
        double avatar = this.IsTouch ? AvatarTouch : Avatar;
        double left = 10 + avatar + 10;
        double room = this.Bounds.Width - left - 10;
        if (room <= 0)
        {
            return;
        }

        for (int i = 0; (i * pitch) < this.Bounds.Height; i++)
        {
            double middle = (i * pitch) + (pitch / 2);
            context.DrawEllipse(fill, null, new Point(10 + (avatar / 2), middle), avatar / 2, avatar / 2);
            Bar(context, fill, new Rect(left, middle - 15, room * s_titles[i % s_titles.Length], 12));
            Bar(context, fill, new Rect(left, middle + 4, room * s_previews[i % s_previews.Length], 10));
        }
    }

    private void DrawBubbles(DrawingContext context, IBrush fill)
    {
        double pitch = this.Pitch;
        double height = pitch - 8;
        for (int i = 0; this.Bounds.Height - (i * pitch) > 0; i++)
        {
            double width = this.Bounds.Width * s_bubbles[i % s_bubbles.Length];
            double x = s_own[i % s_own.Length] ? this.Bounds.Width - width : 0;
            double y = this.Bounds.Height - ((i + 1) * pitch) + 4;
            context.DrawRectangle(fill, null, new Rect(x, y, width, height), 14, 14);
        }
    }

    private static void Bar(DrawingContext context, IBrush fill, Rect bar)
        => context.DrawRectangle(fill, null, bar, bar.Height / 2, bar.Height / 2);
}
