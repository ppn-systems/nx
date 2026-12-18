// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nx.UI.Components.Media;
using Nx.UI.Core.Localization;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Full-screen interactive region selection, resize, move, and markup overlay for screen snipping.
/// </summary>
public sealed class ScreenSnipOverlayControl : Grid
{
    private enum DragMode
    {
        None,
        CreateSelection,
        MoveSelection,
        ResizeNW,
        ResizeN,
        ResizeNE,
        ResizeE,
        ResizeSE,
        ResizeS,
        ResizeSW,
        ResizeW,
        DrawRectangle,
        DrawPen,
    }

    private static readonly SolidColorBrush s_dimBrush = new(Color.FromArgb(136, 0, 0, 0));
    private static readonly Pen s_selectionPen = new(new SolidColorBrush(Color.Parse("#3B82F6")), 2.0);
    private static readonly Pen s_guidePen = new(new SolidColorBrush(Color.FromArgb(130, 255, 255, 255)), 1.0);
    private static readonly Pen s_annotationPen = new(new SolidColorBrush(Color.Parse("#EF4444")), 2.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly SolidColorBrush s_handleFill = new(Colors.White);
    private static readonly Pen s_handleBorder = new(new SolidColorBrush(Color.Parse("#3B82F6")), 1.5);
    private static readonly SolidColorBrush s_pillBg = new(Color.FromArgb(220, 22, 25, 30));
    private static readonly SolidColorBrush s_pillBorder = new(Color.FromArgb(160, 75, 85, 99));

    private readonly Bitmap _frozenBitmap;
    private readonly LocalizationService _loc;
    private readonly SnipSurface _surface;
    private readonly Border _toolbar;
    private readonly Button _rectButton;
    private readonly Button _penButton;
    private readonly Button _undoButton;
    private readonly List<ScreenSnipStroke> _strokes = [];

    private DragMode _dragMode = DragMode.None;
    private ScreenSnipAnnotationKind _activeAnnotation = ScreenSnipAnnotationKind.None;
    private Point _dragStart;
    private Rect _dragOriginSelection;
    private Rect _selectionRect;
    private bool _hasSelection;
    private Point _cursorPos;
    private Rect _inProgressRect;
    private List<Point>? _inProgressPenPoints;

    /// <summary>Initializes a new <see cref="ScreenSnipOverlayControl"/>.</summary>
    public ScreenSnipOverlayControl(Bitmap frozenBitmap, LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(frozenBitmap);
        ArgumentNullException.ThrowIfNull(localization);

        _frozenBitmap = frozenBitmap;
        _loc = localization;

        this.Focusable = true;
        this.ClipToBounds = true;

        _surface = new SnipSurface(this);
        this.Children.Add(_surface);

        _rectButton = CreateToolbarIconButton(
            "M3 5v14h18V5H3zm16 12H5V7h14v10z",
            _loc.SnipDrawRectTooltip,
            () => this.ToggleAnnotationTool(ScreenSnipAnnotationKind.Rectangle));
        _penButton = CreateToolbarIconButton(
            "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04c.39-.39.39-1.02 0-1.41l-2.34-2.34c-.39-.39-1.02-.39-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z",
            _loc.SnipDrawPenTooltip,
            () => this.ToggleAnnotationTool(ScreenSnipAnnotationKind.Pen));
        _undoButton = CreateToolbarIconButton(
            "M12.5 8c-2.65 0-5.05.99-6.9 2.6L2 7v9h9l-3.62-3.62c1.39-1.16 3.16-1.88 5.12-1.88 3.54 0 6.55 2.31 7.6 5.5l2.37-.78C21.08 11.03 17.15 8 12.5 8z",
            _loc.SnipUndoTooltip,
            this.UndoLastStroke);
        _undoButton.IsEnabled = false;

        Button saveButton = CreateToolbarIconButton(
            "M19 9h-4V3H9v6H5l7 7 7-7zM5 18v2h14v-2H5z",
            _loc.SnipSaveTooltip,
            this.RequestSaveCropped);

        Button cancelButton = new()
        {
            Height = 30,
            Padding = new Thickness(12, 0),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse("#262B34")),
            Foreground = new SolidColorBrush(Color.Parse("#E5E7EB")),
            Content = new TextBlock
            {
                Text = _loc.SnipCancelButton,
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        cancelButton.Click += (_, _) => this.CancelSelection();

        Button confirmButton = new()
        {
            Height = 30,
            Padding = new Thickness(14, 0),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse("#2563EB")),
            Foreground = Brushes.White,
            Content = new TextBlock
            {
                Text = _loc.SnipConfirmButton,
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        confirmButton.Click += (_, _) => this.ConfirmSelection();

        StackPanel toolbarRow = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _rectButton,
                _penButton,
                _undoButton,
                saveButton,
                new Border { Width = 1, Height = 18, Background = new SolidColorBrush(Color.Parse("#374151")), Margin = new Thickness(2, 0) },
                cancelButton,
                confirmButton,
            },
        };

        _toolbar = new Border
        {
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(242, 24, 27, 33)),
            BorderBrush = new SolidColorBrush(Color.Parse("#3B4252")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 6),
            BoxShadow = BoxShadows.Parse("0 10 28 0 #66000000"),
            Child = toolbarRow,
        };
        this.Children.Add(_toolbar);

        this.KeyDown += this.OnOverlayKeyDown;
        this.SizeChanged += (_, _) => this.UpdateToolbarPlacement();
    }

    /// <summary>Raised when the user confirms the cropped selection with PNG bytes.</summary>
    public event Action<byte[]>? SnipConfirmed;

    /// <summary>Raised when the user requests saving the cropped selection to disk.</summary>
    public event Action<byte[]>? SnipSaveRequested;

    /// <summary>Raised when the user cancels snipping (<c>Esc</c> or Cancel button).</summary>
    public event Action? SnipCancelled;

    /// <summary>Current logical selection rectangle.</summary>
    public Rect SelectionRect => _selectionRect;

    /// <summary>True when a valid non-empty selection rectangle exists.</summary>
    public bool HasSelection => _hasSelection && _selectionRect.Width >= 4.0 && _selectionRect.Height >= 4.0;

    /// <summary>Sets the selection rectangle directly (used in headless unit tests).</summary>
    public void SetSelectionForTesting(Rect selection)
    {
        _selectionRect = selection;
        _hasSelection = selection.Width >= 4.0 && selection.Height >= 4.0;
        this.UpdateToolbarPlacement();
        _surface.InvalidateVisual();
    }

    /// <summary>Appends an annotation stroke directly (used in headless unit tests).</summary>
    public void AddStrokeForTesting(ScreenSnipStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        _strokes.Add(stroke);
        _undoButton.IsEnabled = _strokes.Count > 0;
        _surface.InvalidateVisual();
    }

    /// <summary>Crops the current selection + annotations and raises <see cref="SnipConfirmed"/>.</summary>
    public void ConfirmSelection()
    {
        if (!this.HasSelection)
        {
            return;
        }

        byte[] png = BitmapCropper.CropToPngBytes(_frozenBitmap, _selectionRect, this.Bounds.Size, _strokes);
        this.SnipConfirmed?.Invoke(png);
    }

    /// <summary>Cancels the snipping operation and raises <see cref="SnipCancelled"/>.</summary>
    public void CancelSelection() => this.SnipCancelled?.Invoke();

    private void RequestSaveCropped()
    {
        if (!this.HasSelection)
        {
            return;
        }

        byte[] png = BitmapCropper.CropToPngBytes(_frozenBitmap, _selectionRect, this.Bounds.Size, _strokes);
        this.SnipSaveRequested?.Invoke(png);
    }

    private void ToggleAnnotationTool(ScreenSnipAnnotationKind tool)
    {
        _activeAnnotation = _activeAnnotation == tool ? ScreenSnipAnnotationKind.None : tool;
        this.UpdateAnnotationButtons();
    }

    private void UpdateAnnotationButtons()
    {
        _rectButton.Background = _activeAnnotation == ScreenSnipAnnotationKind.Rectangle
            ? new SolidColorBrush(Color.Parse("#1D4ED8"))
            : new SolidColorBrush(Color.Parse("#262B34"));
        _penButton.Background = _activeAnnotation == ScreenSnipAnnotationKind.Pen
            ? new SolidColorBrush(Color.Parse("#1D4ED8"))
            : new SolidColorBrush(Color.Parse("#262B34"));
    }

    private void UndoLastStroke()
    {
        if (_strokes.Count > 0)
        {
            _strokes.RemoveAt(_strokes.Count - 1);
            _undoButton.IsEnabled = _strokes.Count > 0;
            _surface.InvalidateVisual();
        }
    }

    private void OnOverlayKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            this.CancelSelection();
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Enter or Key.Return && this.HasSelection)
        {
            this.ConfirmSelection();
            e.Handled = true;
            return;
        }

        bool hasCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (hasCtrl && e.Key == Key.Z)
        {
            this.UndoLastStroke();
            e.Handled = true;
        }
    }

    private void OnSurfacePointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Point pt = this.ClampPoint(e.GetPosition(_surface));
        _cursorPos = pt;
        _dragStart = pt;

        if (e.ClickCount >= 2 && this.HasSelection && _selectionRect.Contains(pt) && _activeAnnotation == ScreenSnipAnnotationKind.None)
        {
            this.ConfirmSelection();
            e.Handled = true;
            return;
        }

        if (this.HasSelection)
        {
            DragMode handleMode = this.HitTestHandle(pt);
            if (handleMode != DragMode.None)
            {
                _dragMode = handleMode;
                _dragOriginSelection = _selectionRect;
                e.Pointer.Capture(_surface);
                e.Handled = true;
                return;
            }

            if (_selectionRect.Contains(pt))
            {
                if (_activeAnnotation == ScreenSnipAnnotationKind.Rectangle)
                {
                    _dragMode = DragMode.DrawRectangle;
                    _inProgressRect = new Rect(pt, new Size(0, 0));
                }
                else if (_activeAnnotation == ScreenSnipAnnotationKind.Pen)
                {
                    _dragMode = DragMode.DrawPen;
                    _inProgressPenPoints = [pt];
                }
                else
                {
                    _dragMode = DragMode.MoveSelection;
                    _dragOriginSelection = _selectionRect;
                }

                e.Pointer.Capture(_surface);
                e.Handled = true;
                return;
            }
        }

        _dragMode = DragMode.CreateSelection;
        _hasSelection = false;
        _strokes.Clear();
        _undoButton.IsEnabled = false;
        _activeAnnotation = ScreenSnipAnnotationKind.None;
        this.UpdateAnnotationButtons();
        _selectionRect = new Rect(pt, new Size(0, 0));
        _toolbar.IsVisible = false;
        e.Pointer.Capture(_surface);
        _surface.InvalidateVisual();
        e.Handled = true;
    }

    private void OnSurfacePointerMoved(PointerEventArgs e)
    {
        Point pt = this.ClampPoint(e.GetPosition(_surface));
        _cursorPos = pt;

        if (_dragMode == DragMode.None)
        {
            this.UpdateCursor(pt);
            if (!_hasSelection)
            {
                _surface.InvalidateVisual();
            }

            return;
        }

        switch (_dragMode)
        {
            case DragMode.CreateSelection:
                _selectionRect = NormalizeRect(_dragStart, pt);
                _hasSelection = _selectionRect.Width >= 4.0 && _selectionRect.Height >= 4.0;
                break;

            case DragMode.MoveSelection:
                this.MoveSelectionRect(pt);
                break;

            case DragMode.ResizeNW:
            case DragMode.ResizeN:
            case DragMode.ResizeNE:
            case DragMode.ResizeE:
            case DragMode.ResizeSE:
            case DragMode.ResizeS:
            case DragMode.ResizeSW:
            case DragMode.ResizeW:
                _selectionRect = this.ComputeResizedRect(_dragMode, _dragOriginSelection, pt);
                this.UpdateToolbarPlacement();
                break;

            case DragMode.DrawRectangle:
                _inProgressRect = NormalizeRect(_dragStart, this.ClampToSelection(pt));
                break;

            case DragMode.DrawPen:
                _inProgressPenPoints?.Add(this.ClampToSelection(pt));
                break;

            case DragMode.None:
            default:
                break;
        }

        _surface.InvalidateVisual();
        e.Handled = true;
    }

    private void MoveSelectionRect(Point pt)
    {
        double dx = pt.X - _dragStart.X;
        double dy = pt.Y - _dragStart.Y;
        double maxX = Math.Max(0.0, this.Bounds.Width - _dragOriginSelection.Width);
        double maxY = Math.Max(0.0, this.Bounds.Height - _dragOriginSelection.Height);
        _selectionRect = new Rect(
            Math.Clamp(_dragOriginSelection.X + dx, 0.0, maxX),
            Math.Clamp(_dragOriginSelection.Y + dy, 0.0, maxY),
            _dragOriginSelection.Width,
            _dragOriginSelection.Height);
        this.UpdateToolbarPlacement();
    }

    private void OnSurfacePointerReleased(PointerReleasedEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        if (_dragMode == DragMode.DrawRectangle && _inProgressRect.Width >= 4.0 && _inProgressRect.Height >= 4.0)
        {
            _strokes.Add(new ScreenSnipStroke(_inProgressRect));
            _undoButton.IsEnabled = true;
        }
        else if (_dragMode == DragMode.DrawPen && _inProgressPenPoints is { Count: >= 2 })
        {
            _strokes.Add(new ScreenSnipStroke([.. _inProgressPenPoints]));
            _undoButton.IsEnabled = true;
        }

        _inProgressRect = default;
        _inProgressPenPoints = null;
        _dragMode = DragMode.None;
        e.Pointer.Capture(null);

        if (_selectionRect.Width >= 4.0 && _selectionRect.Height >= 4.0)
        {
            _hasSelection = true;
            this.UpdateToolbarPlacement();
        }
        else
        {
            _hasSelection = false;
            _toolbar.IsVisible = false;
        }

        _surface.InvalidateVisual();
        e.Handled = true;
    }

    private void RenderSurface(DrawingContext ctx)
    {
        Size size = _surface.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        ctx.DrawImage(_frozenBitmap, new Rect(0, 0, size.Width, size.Height));

        if (!this.HasSelection && _selectionRect.Width < 4.0 && _selectionRect.Height < 4.0)
        {
            ctx.FillRectangle(s_dimBrush, new Rect(0, 0, size.Width, size.Height));
            ctx.DrawLine(s_guidePen, new Point(0, _cursorPos.Y), new Point(size.Width, _cursorPos.Y));
            ctx.DrawLine(s_guidePen, new Point(_cursorPos.X, 0), new Point(_cursorPos.X, size.Height));
            this.DrawHintBanner(ctx, size);
            return;
        }

        // Draw 4 dim rectangles around selectionRect
        Rect sel = _selectionRect;
        if (sel.Y > 0)
        {
            ctx.FillRectangle(s_dimBrush, new Rect(0, 0, size.Width, sel.Y));
        }

        if (sel.Bottom < size.Height)
        {
            ctx.FillRectangle(s_dimBrush, new Rect(0, sel.Bottom, size.Width, size.Height - sel.Bottom));
        }

        if (sel.X > 0)
        {
            ctx.FillRectangle(s_dimBrush, new Rect(0, sel.Y, sel.X, sel.Height));
        }

        if (sel.Right < size.Width)
        {
            ctx.FillRectangle(s_dimBrush, new Rect(sel.Right, sel.Y, size.Width - sel.Right, sel.Height));
        }

        // Draw annotations clipped to selectionRect
        using (ctx.PushClip(sel))
        {
            for (int i = 0; i < _strokes.Count; i++)
            {
                DrawStroke(ctx, _strokes[i]);
            }

            if (_dragMode == DragMode.DrawRectangle && _inProgressRect.Width >= 2.0 && _inProgressRect.Height >= 2.0)
            {
                ctx.DrawRectangle(null, s_annotationPen, _inProgressRect);
            }
            else if (_dragMode == DragMode.DrawPen && _inProgressPenPoints is { Count: >= 2 })
            {
                for (int p = 1; p < _inProgressPenPoints.Count; p++)
                {
                    ctx.DrawLine(s_annotationPen, _inProgressPenPoints[p - 1], _inProgressPenPoints[p]);
                }
            }
        }

        ctx.DrawRectangle(null, s_selectionPen, sel);
        this.DrawResizeHandles(ctx, sel);
        this.DrawDimensionsPill(ctx, sel, size);
    }

    private void DrawHintBanner(DrawingContext ctx, Size surfaceSize)
    {
        FormattedText ft = new(
            _loc.SnipHintBannerText,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            13.0,
            Brushes.White);
        double pillW = ft.Width + 28.0;
        double pillH = ft.Height + 14.0;
        double pillX = Math.Max(12.0, (surfaceSize.Width - pillW) * 0.5);
        Rect pillRect = new(pillX, 20.0, pillW, pillH);
        ctx.DrawRectangle(s_pillBg, new Pen(s_pillBorder, 1.0), new RoundedRect(pillRect, 8.0));
        ctx.DrawText(ft, new Point(pillX + 14.0, 27.0));
    }

    private void DrawDimensionsPill(DrawingContext ctx, Rect sel, Size surfaceSize)
    {
        double scaleX = _frozenBitmap.PixelSize.Width / Math.Max(1.0, surfaceSize.Width);
        double scaleY = _frozenBitmap.PixelSize.Height / Math.Max(1.0, surfaceSize.Height);
        int pxW = Math.Max(1, (int)Math.Round(sel.Width * scaleX));
        int pxH = Math.Max(1, (int)Math.Round(sel.Height * scaleY));
        string text = string.Create(CultureInfo.InvariantCulture, $"{pxW} × {pxH}");

        FormattedText ft = new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            11.5,
            Brushes.White);
        double pillW = ft.Width + 14.0;
        double pillH = ft.Height + 6.0;
        double pillX = Math.Clamp(sel.X, 6.0, Math.Max(6.0, surfaceSize.Width - pillW - 6.0));
        double pillY = sel.Y >= pillH + 10.0 ? sel.Y - pillH - 6.0 : sel.Y + 6.0;
        Rect pillRect = new(pillX, pillY, pillW, pillH);
        ctx.DrawRectangle(s_pillBg, new Pen(s_pillBorder, 1.0), new RoundedRect(pillRect, 5.0));
        ctx.DrawText(ft, new Point(pillX + 7.0, pillY + 3.0));
    }

    private void DrawResizeHandles(DrawingContext ctx, Rect sel)
    {
        Point[] handles = GetHandleCenters(sel);
        for (int i = 0; i < handles.Length; i++)
        {
            Point c = handles[i];
            ctx.DrawRectangle(s_handleFill, s_handleBorder, new Rect(c.X - 4.0, c.Y - 4.0, 8.0, 8.0));
        }
    }

    private static void DrawStroke(DrawingContext ctx, ScreenSnipStroke stroke)
    {
        if (stroke.Kind == ScreenSnipAnnotationKind.Rectangle)
        {
            ctx.DrawRectangle(null, s_annotationPen, stroke.Bounds);
        }
        else if (stroke.Kind == ScreenSnipAnnotationKind.Pen && stroke.Points.Count >= 2)
        {
            for (int p = 1; p < stroke.Points.Count; p++)
            {
                ctx.DrawLine(s_annotationPen, stroke.Points[p - 1], stroke.Points[p]);
            }
        }
    }

    private void UpdateToolbarPlacement()
    {
        if (!this.HasSelection || _dragMode == DragMode.CreateSelection)
        {
            _toolbar.IsVisible = false;
            return;
        }

        _toolbar.IsVisible = true;
        _toolbar.Measure(Size.Infinity);
        Size tbSize = _toolbar.DesiredSize;
        double tbW = tbSize.Width > 0 ? tbSize.Width : 340.0;
        double tbH = tbSize.Height > 0 ? tbSize.Height : 44.0;

        double maxW = Math.Max(tbW + 12.0, this.Bounds.Width);
        double maxH = Math.Max(tbH + 12.0, this.Bounds.Height);

        double left = Math.Clamp(_selectionRect.Right - tbW, 8.0, maxW - tbW - 8.0);
        double top = _selectionRect.Bottom + 10.0;
        if (top + tbH > maxH - 8.0)
        {
            top = _selectionRect.Y - tbH - 10.0;
            if (top < 8.0)
            {
                top = Math.Clamp(_selectionRect.Bottom - tbH - 10.0, 8.0, maxH - tbH - 8.0);
            }
        }

        _toolbar.Margin = new Thickness(left, top, 0, 0);
    }

    private DragMode HitTestHandle(Point pt)
    {
        Point[] centers = GetHandleCenters(_selectionRect);
        DragMode[] modes =
        [
            DragMode.ResizeNW,
            DragMode.ResizeN,
            DragMode.ResizeNE,
            DragMode.ResizeE,
            DragMode.ResizeSE,
            DragMode.ResizeS,
            DragMode.ResizeSW,
            DragMode.ResizeW,
        ];

        for (int i = 0; i < centers.Length; i++)
        {
            if (Math.Abs(pt.X - centers[i].X) <= 8.0 && Math.Abs(pt.Y - centers[i].Y) <= 8.0)
            {
                return modes[i];
            }
        }

        return DragMode.None;
    }

    private void UpdateCursor(Point pt)
    {
        if (!this.HasSelection)
        {
            _surface.Cursor = new Cursor(StandardCursorType.Cross);
            return;
        }

        DragMode handle = this.HitTestHandle(pt);
        _surface.Cursor = handle switch
        {
            DragMode.ResizeNW or DragMode.ResizeSE => new Cursor(StandardCursorType.TopLeftCorner),
            DragMode.ResizeNE or DragMode.ResizeSW => new Cursor(StandardCursorType.TopRightCorner),
            DragMode.ResizeN or DragMode.ResizeS => new Cursor(StandardCursorType.SizeNorthSouth),
            DragMode.ResizeE or DragMode.ResizeW => new Cursor(StandardCursorType.SizeWestEast),
            DragMode.None or DragMode.CreateSelection or DragMode.MoveSelection or DragMode.DrawRectangle or DragMode.DrawPen or _ when _selectionRect.Contains(pt) => _activeAnnotation == ScreenSnipAnnotationKind.None
                ? new Cursor(StandardCursorType.SizeAll)
                : new Cursor(StandardCursorType.Cross),
            DragMode.None or DragMode.CreateSelection or DragMode.MoveSelection or DragMode.DrawRectangle or DragMode.DrawPen or _ => new Cursor(StandardCursorType.Cross),
        };
    }

    private Rect ComputeResizedRect(DragMode mode, Rect orig, Point pt)
    {
        double left = orig.Left;
        double top = orig.Top;
        double right = orig.Right;
        double bottom = orig.Bottom;

        if (mode is DragMode.ResizeNW or DragMode.ResizeW or DragMode.ResizeSW)
        {
            left = pt.X;
        }

        if (mode is DragMode.ResizeNE or DragMode.ResizeE or DragMode.ResizeSE)
        {
            right = pt.X;
        }

        if (mode is DragMode.ResizeNW or DragMode.ResizeN or DragMode.ResizeNE)
        {
            top = pt.Y;
        }

        if (mode is DragMode.ResizeSW or DragMode.ResizeS or DragMode.ResizeSE)
        {
            bottom = pt.Y;
        }

        return NormalizeRect(new Point(left, top), new Point(right, bottom));
    }

    private Point ClampPoint(Point pt)
        => new(
            Math.Clamp(pt.X, 0.0, Math.Max(0.0, this.Bounds.Width)),
            Math.Clamp(pt.Y, 0.0, Math.Max(0.0, this.Bounds.Height)));

    private Point ClampToSelection(Point pt)
        => new(
            Math.Clamp(pt.X, _selectionRect.Left, _selectionRect.Right),
            Math.Clamp(pt.Y, _selectionRect.Top, _selectionRect.Bottom));

    private static Rect NormalizeRect(Point a, Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(a.X - b.X);
        double h = Math.Abs(a.Y - b.Y);
        return new Rect(x, y, w, h);
    }

    private static Point[] GetHandleCenters(Rect r)
        =>
        [
            new(r.Left, r.Top),
            new(r.Left + (r.Width * 0.5), r.Top),
            new(r.Right, r.Top),
            new(r.Right, r.Top + (r.Height * 0.5)),
            new(r.Right, r.Bottom),
            new(r.Left + (r.Width * 0.5), r.Bottom),
            new(r.Left, r.Bottom),
            new(r.Left, r.Top + (r.Height * 0.5)),
        ];

    private static Button CreateToolbarIconButton(string pathData, string tooltip, Action onClick)
    {
        Button btn = new()
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse("#262B34")),
            Foreground = new SolidColorBrush(Color.Parse("#E5E7EB")),
            Content = new PathIcon
            {
                Data = StreamGeometry.Parse(pathData),
                Width = 14,
                Height = 14,
            },
        };
        ToolTip.SetTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private sealed class SnipSurface : Control
    {
        private readonly ScreenSnipOverlayControl _owner;

        public SnipSurface(ScreenSnipOverlayControl owner)
        {
            _owner = owner;
            this.Cursor = new Cursor(StandardCursorType.Cross);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            _owner.RenderSurface(context);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _owner.OnSurfacePointerPressed(e);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            _owner.OnSurfacePointerMoved(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _owner.OnSurfacePointerReleased(e);
        }
    }
}
