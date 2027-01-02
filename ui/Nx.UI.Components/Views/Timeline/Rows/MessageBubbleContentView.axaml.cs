// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>
/// What the bubble of a message holds on either side: quote, text, poll, attachment, the removed and the recalled state
/// and the line of time and marks. It is the bubble's panel itself, so a row holds no control for it.
/// </summary>
public sealed partial class MessageBubbleContentView : BubblePanel
{
    private const string Mine = "mine";

    /// <summary>Initializes a new <see cref="MessageBubbleContentView"/>.</summary>
    public MessageBubbleContentView() => this.InitializeComponent();

    /// <summary>Whether the bubble is on the member's own side, which sets the colours.</summary>
    public bool IsOutgoing
    {
        get => this.Classes.Contains(Mine);
        set
        {
            this.Classes.Set(Mine, value);
            MetaBox.Classes.Set(Mine, value);
            BodyText.IsOutgoing = value;
        }
    }

    /// <summary>The row's line above the body that names the sender.</summary>
    public Control? Header
    {
        get;
        set
        {
            if (field is not null)
            {
                _ = this.Children.Remove(field);
            }

            field = value;
            if (value is not null)
            {
                this.Children.Insert(0, value);
            }
        }
    }

    /// <summary>The row's delivery ticks, at the end of the line with the time.</summary>
    public Control? Ticks
    {
        get;
        set
        {
            if (field is not null)
            {
                _ = MetaLine.Children.Remove(field);
            }

            field = value;
            if (value is not null)
            {
                MetaLine.Children.Add(value);
            }
        }
    }
}
