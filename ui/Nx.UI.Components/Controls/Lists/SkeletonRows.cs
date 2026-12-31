// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>What the blocks of <see cref="SkeletonRows"/> stand for.</summary>
public enum SkeletonKind
{
    /// <summary>Rows of the conversation list, from the top.</summary>
    ChatRows,

    /// <summary>Message bubbles, up from the bottom.</summary>
    MessageBubbles,

    /// <summary>Rows of the list of customers in care.</summary>
    CustomerRows,

    /// <summary>Cards of a column of the board.</summary>
    BoardCards,

    /// <summary>Rows of the book of all customers: a table line, or two lines on a phone.</summary>
    BookRows,

    /// <summary>The sales care card of one customer, under its heading.</summary>
    CareCard,

    /// <summary>Rows of the friends list: a picture and two lines.</summary>
    FriendRows,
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

    /// <summary>Identifies the <see cref="HasDeal"/> styled property.</summary>
    public static readonly StyledProperty<bool> HasDealProperty =
        AvaloniaProperty.Register<SkeletonRows, bool>(nameof(HasDeal), defaultValue: true);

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

    // A row of the customers: the picture with the space around it, and the gap to the next.
    private const double CustomerPitch = 64;
    private const double CardPitch = 66;
    private const double BookPitch = 54;
    private const double BookPitchTouch = 58;

    // A friend's row with its margin, and its picture.
    private const double FriendPitch = 62;
    private const double FriendPitchTouch = 68;
    private const double FriendAvatar = 40;

    private static readonly double[] s_titles = [0.45, 0.6, 0.35, 0.5];
    private static readonly double[] s_previews = [0.75, 0.55, 0.85, 0.65];
    private static readonly double[] s_bubbles = [0.55, 0.38, 0.62, 0.3, 0.48];
    private static readonly bool[] s_own = [false, true, false, false, true];

    static SkeletonRows()
    {
        AffectsRender<SkeletonRows>(KindProperty, IsTouchProperty, HasDealProperty, FillProperty);
        AffectsMeasure<SkeletonRows>(KindProperty, IsTouchProperty, HasDealProperty);
    }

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

    /// <summary>For the care card: true when the customer has an open deal.</summary>
    public bool HasDeal
    {
        get => this.GetValue(HasDealProperty);
        set => this.SetValue(HasDealProperty, value);
    }

    /// <summary>The colour of the blocks.</summary>
    public IBrush? Fill
    {
        get => this.GetValue(FillProperty);
        set => this.SetValue(FillProperty, value);
    }

    /// <summary>How far apart two rows start; the whole height for the care card.</summary>
    public double Pitch => this.Kind switch
    {
        SkeletonKind.ChatRows => this.IsTouch ? ChatPitchTouch : ChatPitch,
        SkeletonKind.CustomerRows => CustomerPitch,
        SkeletonKind.BoardCards => CardPitch,
        SkeletonKind.BookRows => this.IsTouch ? BookPitchTouch : BookPitch,
        SkeletonKind.FriendRows => this.IsTouch ? FriendPitchTouch : FriendPitch,
        // One gap more than between the parts: the card starts with a line that has no height without pipelines.
        SkeletonKind.CareCard => this.CareHeights().Sum() + (this.CareHeights().Length * CareGap),
        SkeletonKind.MessageBubbles or _ => this.IsTouch ? MessagePitchTouch : MessagePitch,
    };

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
        => this.Kind == SkeletonKind.CareCard ? new Size(0, this.Pitch) : base.MeasureOverride(availableSize);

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
        else if (this.Kind == SkeletonKind.FriendRows)
        {
            this.DrawFriendRows(context, fill);
        }
        else if (this.Kind == SkeletonKind.CareCard)
        {
            this.DrawCareCard(context, fill);
        }
        else
        {
            this.DrawCustomers(context, fill);
        }
    }

    private const double CareGap = 8;

    // The parts of the card from the top: steps, the task or the line that adds one, the need, the outcome, the history.
    private double[] CareHeights()
    {
        double button = this.IsTouch ? 44 : 30;
        double steps = this.IsTouch ? 48 : 36;
        return this.HasDeal ? [steps, button, button, button, button] : [button, button, button];
    }

    private void DrawCareCard(DrawingContext context, IBrush fill)
    {
        double[] heights = this.CareHeights();
        double width = this.Bounds.Width;
        double y = CareGap;
        for (int i = 0; i < heights.Length; i++)
        {
            double share = s_titles[i % s_titles.Length];
            Bar(context, fill, new Rect(0, y + (heights[i] / 2) - 6, width * share, 12));
            y += heights[i] + CareGap;
        }
    }

    // A picture and two lines, as a row, a card or a line of the book has them.
    private void DrawCustomers(DrawingContext context, IBrush fill)
    {
        double pitch = this.Pitch;
        bool table = this.Kind == SkeletonKind.BookRows && !this.IsTouch;
        double avatar = table ? 40 : 44;
        double edge = this.Kind == SkeletonKind.BoardCards ? 11 : 10;
        double left = edge + avatar + 10;
        double room = this.Bounds.Width - left - edge;
        if (room <= 0)
        {
            return;
        }

        for (int i = 0; (i * pitch) < this.Bounds.Height; i++)
        {
            double middle = (i * pitch) + (pitch / 2);
            context.DrawEllipse(fill, null, new Point(edge + (avatar / 2), middle), avatar / 2, avatar / 2);
            if (table)
            {
                Bar(context, fill, new Rect(left, middle - 6, room * s_titles[i % s_titles.Length], 12));
                continue;
            }

            Bar(context, fill, new Rect(left, middle - 14, room * s_titles[i % s_titles.Length], 12));
            Bar(context, fill, new Rect(left, middle + 4, room * s_previews[i % s_previews.Length], 10));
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

    // The picture and the two lines where the row has them: its padding of 8, then 12 to the name.
    private void DrawFriendRows(DrawingContext context, IBrush fill)
    {
        double pitch = this.Pitch;
        double left = 8 + FriendAvatar + 12;
        double room = this.Bounds.Width - left - 8;
        if (room <= 0)
        {
            return;
        }

        for (int i = 0; (i * pitch) < this.Bounds.Height; i++)
        {
            double middle = (i * pitch) + (pitch / 2);
            context.DrawEllipse(fill, null, new Point(8 + (FriendAvatar / 2), middle), FriendAvatar / 2, FriendAvatar / 2);
            Bar(context, fill, new Rect(left, middle - 14, room * s_titles[i % s_titles.Length], 12));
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
