// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nx.UI.Components.Controls;

namespace Nx.UI.Components.Media;

/// <summary>
/// Crops a region from a captured <see cref="Bitmap"/>, composites optional markup strokes, and encodes PNG bytes.
/// </summary>
public static class BitmapCropper
{
    /// <summary>
    /// Crops <paramref name="logicalSelection"/> from <paramref name="sourceBitmap"/> and returns PNG bytes.
    /// </summary>
    public static byte[] CropToPngBytes(
        Bitmap sourceBitmap,
        Rect logicalSelection,
        Size logicalSurfaceSize,
        List<ScreenSnipStroke>? strokes = null)
    {
        ArgumentNullException.ThrowIfNull(sourceBitmap);

        double surfaceW = Math.Max(1.0, logicalSurfaceSize.Width);
        double surfaceH = Math.Max(1.0, logicalSurfaceSize.Height);
        double scaleX = sourceBitmap.PixelSize.Width / surfaceW;
        double scaleY = sourceBitmap.PixelSize.Height / surfaceH;

        int cropX = Math.Clamp((int)Math.Round(logicalSelection.X * scaleX), 0, Math.Max(0, sourceBitmap.PixelSize.Width - 1));
        int cropY = Math.Clamp((int)Math.Round(logicalSelection.Y * scaleY), 0, Math.Max(0, sourceBitmap.PixelSize.Height - 1));
        int cropW = Math.Clamp((int)Math.Round(logicalSelection.Width * scaleX), 1, sourceBitmap.PixelSize.Width - cropX);
        int cropH = Math.Clamp((int)Math.Round(logicalSelection.Height * scaleY), 1, sourceBitmap.PixelSize.Height - cropY);

        double dpiScaleX = sourceBitmap.Dpi.X > 0 ? sourceBitmap.Dpi.X / 96.0 : 1.0;
        double dpiScaleY = sourceBitmap.Dpi.Y > 0 ? sourceBitmap.Dpi.Y / 96.0 : 1.0;
        Rect sourceDipRect = new(cropX / dpiScaleX, cropY / dpiScaleY, cropW / dpiScaleX, cropH / dpiScaleY);
        Rect destDipRect = new(0, 0, cropW, cropH);

        using RenderTargetBitmap target = new(new PixelSize(cropW, cropH), new Vector(96, 96));
        using (DrawingContext ctx = target.CreateDrawingContext())
        {
            ctx.DrawImage(sourceBitmap, sourceDipRect, destDipRect);

            if (strokes is { Count: > 0 })
            {
                Pen strokePen = new(Brushes.Red, Math.Max(2.0, 2.5 * scaleX), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                for (int i = 0; i < strokes.Count; i++)
                {
                    ScreenSnipStroke stroke = strokes[i];
                    if (stroke.Kind == ScreenSnipAnnotationKind.Rectangle)
                    {
                        Rect r = new(
                            (stroke.Bounds.X - logicalSelection.X) * scaleX,
                            (stroke.Bounds.Y - logicalSelection.Y) * scaleY,
                            stroke.Bounds.Width * scaleX,
                            stroke.Bounds.Height * scaleY);
                        ctx.DrawRectangle(null, strokePen, r);
                    }
                    else if (stroke.Kind == ScreenSnipAnnotationKind.Pen && stroke.Points.Count >= 2)
                    {
                        for (int p = 1; p < stroke.Points.Count; p++)
                        {
                            Point p1 = new(
                                (stroke.Points[p - 1].X - logicalSelection.X) * scaleX,
                                (stroke.Points[p - 1].Y - logicalSelection.Y) * scaleY);
                            Point p2 = new(
                                (stroke.Points[p].X - logicalSelection.X) * scaleX,
                                (stroke.Points[p].Y - logicalSelection.Y) * scaleY);
                            ctx.DrawLine(strokePen, p1, p2);
                        }
                    }
                }
            }
        }

        using MemoryStream ms = new();
        target.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
