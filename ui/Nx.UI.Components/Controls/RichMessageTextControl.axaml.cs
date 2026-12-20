// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Nx.UI.Components.Services;
using Nx.UI.Core.Text;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Renders tokenized message body spans with distinct highlighting and clickable navigation
/// for <c>http://</c>, <c>https://</c>, <c>www.</c>, and email links alongside <c>@mention</c> tokens.
/// </summary>
public sealed partial class RichMessageTextControl : UserControl
{
    private const double ClickDragThresholdSquared = 25.0;

    private static readonly SolidColorBrush s_fallbackOtherText = new(Color.Parse("#E8ECF2"));
    private static readonly SolidColorBrush s_fallbackMineText = new(Color.Parse("#EEF3FA"));
    private static readonly SolidColorBrush s_fallbackNoteText = new(Color.Parse("#F5DFB0"));
    private static readonly SolidColorBrush s_fallbackOtherMention = new(Color.Parse("#58A6FF"));
    private static readonly SolidColorBrush s_fallbackMineMention = new(Color.Parse("#7DD3FC"));
    private static readonly SolidColorBrush s_fallbackNoteAccent = new(Color.Parse("#F0A538"));
    private static readonly FontFamily s_codeFontFamily = new("Consolas, Menlo, monospace");
    private static readonly SolidColorBrush s_codeBackground = new(Color.FromArgb(48, 128, 128, 128));
    private static readonly Cursor s_handCursor = new(StandardCursorType.Hand);

    private readonly List<(int Start, int End, Uri TargetUri)> _linkRanges = [];
    private IReadOnlyList<MessageTextSpan>? _renderedSpans;
    private bool _renderedIsOutgoing;
    private bool _renderedIsInternalNote;
    private ThemeVariant? _renderedTheme;
    private bool _hasRendered;
    private Point _pressedPoint;
    private Uri? _pressedLinkUri;

    /// <summary>Identifies the <see cref="Spans"/> styled property.</summary>
    public static readonly StyledProperty<IReadOnlyList<MessageTextSpan>?> SpansProperty =
        AvaloniaProperty.Register<RichMessageTextControl, IReadOnlyList<MessageTextSpan>?>(nameof(Spans));

    /// <summary>Identifies the <see cref="IsOutgoing"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsOutgoingProperty =
        AvaloniaProperty.Register<RichMessageTextControl, bool>(nameof(IsOutgoing));

    /// <summary>Identifies the <see cref="IsInternalNote"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsInternalNoteProperty =
        AvaloniaProperty.Register<RichMessageTextControl, bool>(nameof(IsInternalNote));

    /// <summary>Identifies the <see cref="IsCopyBlocked"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsCopyBlockedProperty =
        AvaloniaProperty.Register<RichMessageTextControl, bool>(nameof(IsCopyBlocked));

    /// <summary>Initializes a new <see cref="RichMessageTextControl"/>.</summary>
    public RichMessageTextControl()
    {
        this.InitializeComponent();
        this.TextHost.CopyingToClipboard += this.OnTextHostCopyingToClipboard;
        this.ActualThemeVariantChanged += this.OnActualThemeVariantChanged;
        this.TextHost.AddHandler(InputElement.PointerMovedEvent, this.OnTextHostPointerMoved, RoutingStrategies.Tunnel);
        this.TextHost.AddHandler(InputElement.PointerPressedEvent, this.OnTextHostPointerPressed, RoutingStrategies.Tunnel);
        this.TextHost.AddHandler(InputElement.PointerReleasedEvent, this.OnTextHostPointerReleased, RoutingStrategies.Tunnel);
        this.TextHost.PointerExited += this.OnTextHostPointerExited;
    }

    /// <summary>Tokenized message spans to render.</summary>
    public IReadOnlyList<MessageTextSpan>? Spans
    {
        get => this.GetValue(SpansProperty);
        set => this.SetValue(SpansProperty, value);
    }

    /// <summary>True when rendered inside an outgoing bubble.</summary>
    public bool IsOutgoing
    {
        get => this.GetValue(IsOutgoingProperty);
        set => this.SetValue(IsOutgoingProperty, value);
    }

    /// <summary>True when rendered inside an omnichannel internal-note card.</summary>
    public bool IsInternalNote
    {
        get => this.GetValue(IsInternalNoteProperty);
        set => this.SetValue(IsInternalNoteProperty, value);
    }

    /// <summary>True when the room blocks sharing: selection copy (Ctrl+C, context menu) is cancelled and the selection cleared.</summary>
    public bool IsCopyBlocked
    {
        get => this.GetValue(IsCopyBlockedProperty);
        set => this.SetValue(IsCopyBlockedProperty, value);
    }

    /// <summary>Returns the target <see cref="Uri"/> at <paramref name="pointInTextHost"/>, or <see langword="null"/> if none.</summary>
    public Uri? TryHitTestLink(Point pointInTextHost)
    {
        if (_linkRanges.Count == 0)
        {
            return null;
        }

        Thickness pad = this.TextHost.Padding;
        Point layoutPoint = new(pointInTextHost.X - pad.Left, pointInTextHost.Y - pad.Top);
        if (layoutPoint.X < 0.0 || layoutPoint.Y < 0.0)
        {
            return null;
        }

        TextLayout layout = this.TextHost.TextLayout;
        if (layoutPoint.X > layout.WidthIncludingTrailingWhitespace + 1.0 || layoutPoint.Y > layout.Height + 1.0)
        {
            return null;
        }

        TextHitTestResult hit = layout.HitTestPoint(layoutPoint);
        if (!hit.IsInside)
        {
            return null;
        }

        int charIndex = hit.CharacterHit.FirstCharacterIndex;
        for (int i = 0; i < _linkRanges.Count; i++)
        {
            (int start, int end, Uri targetUri) = _linkRanges[i];
            if (charIndex >= start && charIndex < end)
            {
                return targetUri;
            }
        }

        return null;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.RebuildInlinesIfNeeded();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Property == SpansProperty
            || change.Property == IsOutgoingProperty
            || change.Property == IsInternalNoteProperty)
        {
            this.RebuildInlinesIfNeeded();
        }
        else if (change.Property == IsCopyBlockedProperty)
        {
            if (this.IsCopyBlocked)
            {
                this.TextHost.ClearSelection();
            }
        }
    }

    private void OnTextHostCopyingToClipboard(object? sender, RoutedEventArgs e)
    {
        if (this.IsCopyBlocked)
        {
            e.Handled = true;
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
        => this.RebuildInlinesIfNeeded(force: true);

    private void OnTextHostPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_linkRanges.Count == 0)
        {
            return;
        }

        Uri? hovered = this.TryHitTestLink(e.GetPosition(this.TextHost));
        Cursor? desired = hovered is not null ? s_handCursor : null;
        if (!ReferenceEquals(this.TextHost.Cursor, desired))
        {
            this.TextHost.Cursor = desired;
        }
    }

    private void OnTextHostPointerExited(object? sender, PointerEventArgs e)
    {
        _pressedLinkUri = null;
        if (this.TextHost.Cursor is not null)
        {
            this.TextHost.Cursor = null;
        }
    }

    private void OnTextHostPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressedLinkUri = null;
        if (_linkRanges.Count == 0)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this.TextHost);
        if (point.Properties.IsLeftButtonPressed && e.ClickCount == 1)
        {
            _pressedPoint = point.Position;
            _pressedLinkUri = this.TryHitTestLink(_pressedPoint);
        }
    }

    private void OnTextHostPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        Uri? candidate = _pressedLinkUri;
        _pressedLinkUri = null;
        if (candidate is null || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        Point releasePoint = e.GetPosition(this.TextHost);
        double dx = releasePoint.X - _pressedPoint.X;
        double dy = releasePoint.Y - _pressedPoint.Y;
        if ((dx * dx) + (dy * dy) > ClickDragThresholdSquared)
        {
            return;
        }

        if (Math.Abs(this.TextHost.SelectionEnd - this.TextHost.SelectionStart) > 0)
        {
            return;
        }

        if (Equals(this.TryHitTestLink(releasePoint), candidate))
        {
            _ = ExternalUriLauncher.LaunchAsync(this, candidate);
        }
    }

    private void RebuildInlinesIfNeeded(bool force = false)
    {
        IReadOnlyList<MessageTextSpan>? spans = this.Spans;
        bool isOutgoing = this.IsOutgoing;
        bool isInternalNote = this.IsInternalNote;
        ThemeVariant? theme = this.ActualThemeVariant;

        if (!force
            && _hasRendered
            && ReferenceEquals(_renderedSpans, spans)
            && _renderedIsOutgoing == isOutgoing
            && _renderedIsInternalNote == isInternalNote
            && Equals(_renderedTheme, theme))
        {
            return;
        }

        _hasRendered = true;
        _renderedSpans = spans;
        _renderedIsOutgoing = isOutgoing;
        _renderedIsInternalNote = isInternalNote;
        _renderedTheme = theme;
        _linkRanges.Clear();
        _pressedLinkUri = null;
        if (this.TextHost.Cursor is not null)
        {
            this.TextHost.Cursor = null;
        }

        IBrush baseBrush = isInternalNote
            ? this.ResolveBrush("Nx.InternalNoteText", s_fallbackNoteText)
            : this.ResolveBrush(
                isOutgoing ? "Nx.BubbleMineText" : "Nx.TextPrimary",
                isOutgoing ? s_fallbackMineText : s_fallbackOtherText);
        this.TextHost.Foreground = baseBrush;

        InlineCollection? inlines = this.TextHost.Inlines;
        if (spans is null || spans.Count == 0)
        {
            if (inlines is not null && inlines.Count > 0)
            {
                inlines.Clear();
            }

            this.TextHost.Text = string.Empty;
            return;
        }

        // Fast path for plain unformatted single-span messages: avoid Run/InlineCollection allocations.
        if (spans.Count == 1
            && spans[0].Kind == MessageTextSpanKind.Plain
            && spans[0].Style == MessageTextStyle.None)
        {
            if (inlines is not null && inlines.Count > 0)
            {
                inlines.Clear();
            }

            this.TextHost.Text = spans[0].Text ?? string.Empty;
            return;
        }

        if (inlines is null)
        {
            return;
        }

        this.TextHost.Text = null;
        inlines.Clear();

        IBrush accentBrush = isInternalNote
            ? this.ResolveBrush("Nx.InternalNoteAccent", s_fallbackNoteAccent)
            : this.ResolveBrush(
                isOutgoing ? "Nx.MentionTextMine" : "Nx.MentionTextOther",
                isOutgoing ? s_fallbackMineMention : s_fallbackOtherMention);

        int charOffset = 0;
        for (int i = 0; i < spans.Count; i++)
        {
            MessageTextSpan span = spans[i];
            if (string.IsNullOrEmpty(span.Text))
            {
                continue;
            }

            switch (span.Kind)
            {
                case MessageTextSpanKind.Mention:
                    inlines.Add(new Run(span.Text)
                    {
                        FontWeight = FontWeight.SemiBold,
                        Foreground = accentBrush,
                    });
                    break;
                case MessageTextSpanKind.Link:
                    if (ExternalLinkValidator.TryNormalizeExternalUri(span.Text, out Uri? targetUri) && targetUri is not null)
                    {
                        _linkRanges.Add((charOffset, charOffset + span.Text.Length, targetUri));
                    }

                    inlines.Add(new Run(span.Text)
                    {
                        Foreground = accentBrush,
                        TextDecorations = TextDecorations.Underline,
                    });
                    break;
                case MessageTextSpanKind.Plain:
                default:
                    Run run = new(span.Text);
                    if ((span.Style & MessageTextStyle.Bold) != 0)
                    {
                        run.FontWeight = FontWeight.Bold;
                    }

                    if ((span.Style & MessageTextStyle.Italic) != 0)
                    {
                        run.FontStyle = FontStyle.Italic;
                    }

                    if ((span.Style & MessageTextStyle.Underline) != 0)
                    {
                        run.TextDecorations = TextDecorations.Underline;
                    }
                    else if ((span.Style & MessageTextStyle.Strikethrough) != 0)
                    {
                        run.TextDecorations = TextDecorations.Strikethrough;
                    }

                    if ((span.Style & MessageTextStyle.Code) != 0)
                    {
                        run.FontFamily = s_codeFontFamily;
                        run.Background = s_codeBackground;
                    }

                    inlines.Add(run);
                    break;
            }

            charOffset += span.Text.Length;
        }
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
        => this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush
            ? brush
            : fallback;
}
