// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.Versioning;
using static Nx.Install.Presentation.Win32;

namespace Nx.Install.Presentation;

/// <summary>Draws controls with GDI at one scale and one theme.</summary>
[SupportedOSPlatform("windows")]
internal readonly struct SetupPainter(nint hdc, uint dpi, SetupTheme theme)
{
    internal unsafe void Fill(RECT area, uint color)
    {
        nint brush = CreateSolidBrush(color);
        _ = FillRect(hdc, &area, brush);
        _ = DeleteObject(brush);
    }

    internal unsafe void Text(string text, Box box, int size, int weight, uint color, uint format)
    {
        nint font = CreateFontW(-this.Scale(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint previous = SelectObject(hdc, font);
        _ = SetBkMode(hdc, TransparentBkMode);
        _ = SetTextColor(hdc, color);
        RECT area = this.Area(box);
        _ = DrawTextW(hdc, text, -1, &area, format | DtNoPrefix);
        _ = SelectObject(hdc, previous);
        _ = DeleteObject(font);
    }

    // The width of one line, in logical units.
    private unsafe int Measure(string text, int size, int weight)
    {
        nint font = CreateFontW(-this.Scale(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint previous = SelectObject(hdc, font);
        RECT area = default;
        _ = DrawTextW(hdc, text, -1, &area, DtCalcRect | DtSingleLine | DtNoPrefix);
        _ = SelectObject(hdc, previous);
        _ = DeleteObject(font);
        return (int)Math.Ceiling(area.right * 96.0 / dpi);
    }

    internal void Draw(WizardControl control, bool focused)
    {
        Box box = control.Bounds;
        uint ink = control.Enabled ? theme.Ink : theme.MutedInk;
        switch (control.Kind)
        {
            case ControlKind.Text:
                this.Text(control.Text, box, 15, 400, theme.Ink, DtWordBreak);
                break;
            case ControlKind.Note:
                this.Text(control.Text, box, 13, 400, theme.MutedInk, DtWordBreak | DtEndEllipsis);
                break;
            case ControlKind.Warning:
                this.Text(control.Text, box, 14, 600, theme.Danger, DtWordBreak);
                break;
            case ControlKind.Progress:
                this.Rounded(box, theme.Border, theme.Border, 1);
                int filled = (int)Math.Round(box.Width * Math.Clamp(control.Value, 0d, 1d));
                if (filled > 0)
                {
                    this.Rounded(box with { Width = Math.Max(filled, box.Height) }, theme.Accent, theme.Accent, 1);
                }

                break;
            case ControlKind.Button:
                uint fill = !control.Enabled ? theme.Footer : control.Danger ? theme.Danger : control.Primary ? theme.Accent : theme.Card;
                uint text = !control.Enabled ? theme.MutedInk : control.Danger ? (theme.IsDark ? 0x00141414u : 0x00FFFFFFu) : control.Primary ? theme.AccentInk : theme.Ink;
                uint edge = control.Enabled && (control.Primary || control.Danger) ? fill : theme.Border;
                this.Rounded(box, fill, edge, 1);
                this.Text(control.Text, box, 14, 600, text, DtCenter | DtVCenter | DtSingleLine | DtEndEllipsis);
                if (focused)
                {
                    this.Ring(box);
                }

                break;
            case ControlKind.Combo:
                this.Rounded(box, theme.Card, focused ? theme.Accent : theme.Border, focused ? 2 : 1);
                this.Text(control.Text, box with { X = box.X + 12, Width = box.Width - 44 }, 14, 400, ink, DtVCenter | DtSingleLine | DtEndEllipsis);
                this.Text("▾", box with { X = box.X + box.Width - 30, Width = 20 }, 14, 400, ink, DtCenter | DtVCenter | DtSingleLine);
                break;
            case ControlKind.Radio:
                this.Rounded(box, theme.Card, control.Checked || focused ? theme.Accent : theme.Border, focused ? 2 : 1);
                Box ring = new(box.X + 16, box.Y + ((box.Height - 18) / 2), 18, 18);
                this.Rounded(ring, theme.Card, control.Checked ? theme.Accent : theme.MutedInk, 2, ring.Width);
                if (control.Checked)
                {
                    this.Rounded(new Box(ring.X + 5, ring.Y + 5, 8, 8), theme.Accent, theme.Accent, 1, 8);
                }

                this.Text(control.Text, box with { X = box.X + 48, Width = box.Width - 60 }, 15, 600, theme.Ink, DtVCenter | DtSingleLine);
                break;
            case ControlKind.Check:
                Box mark = new(box.X + 4, box.Y + ((box.Height - 18) / 2), 18, 18);
                uint marked = control.Danger ? theme.Danger : theme.Accent;
                this.Rounded(mark, control.Checked ? marked : theme.Card, control.Checked ? marked : theme.MutedInk, 1, 5);
                if (control.Checked)
                {
                    this.Text("✓", mark, 14, 700, control.Danger ? (theme.IsDark ? 0x00141414u : 0x00FFFFFFu) : theme.AccentInk, DtCenter | DtVCenter | DtSingleLine);
                }

                this.Text(control.Text, box with { X = box.X + 32, Width = box.Width - 36 }, 14, 400, ink, DtVCenter | DtSingleLine | DtEndEllipsis);
                if (focused)
                {
                    this.Ring(box);
                }

                break;
            case ControlKind.Link:
                int before = control.Prefix.Length == 0 ? 0 : this.Measure(control.Prefix, 13, 400);
                if (before > 0)
                {
                    this.Text(control.Prefix, box, 13, 400, theme.Ink, DtVCenter | DtSingleLine);
                }

                this.Text(control.Text, box with { X = box.X + before, Width = box.Width - before }, 13, 600, theme.Accent, DtVCenter | DtSingleLine | DtEndEllipsis);
                if (focused)
                {
                    this.Ring(box);
                }

                break;
            default:
                break;
        }
    }

    // A second outline outside the control, seen on a filled button too.
    private void Ring(Box box)
    {
        RECT area = this.Area(new Box(box.X - 3, box.Y - 3, box.Width + 6, box.Height + 6));
        int thickness = Math.Max(2, this.Scale(2));
        this.Fill(new RECT { left = area.left, top = area.top, right = area.right, bottom = area.top + thickness }, theme.Ink);
        this.Fill(new RECT { left = area.left, top = area.bottom - thickness, right = area.right, bottom = area.bottom }, theme.Ink);
        this.Fill(new RECT { left = area.left, top = area.top, right = area.left + thickness, bottom = area.bottom }, theme.Ink);
        this.Fill(new RECT { left = area.right - thickness, top = area.top, right = area.right, bottom = area.bottom }, theme.Ink);
    }

    private void Rounded(Box box, uint fill, uint edge, int width, int radius = 8)
    {
        nint pen = CreatePen(0, Math.Max(1, this.Scale(width)), edge);
        nint brush = CreateSolidBrush(fill);
        nint oldPen = SelectObject(hdc, pen);
        nint oldBrush = SelectObject(hdc, brush);
        RECT area = this.Area(box);
        _ = RoundRect(hdc, area.left, area.top, area.right, area.bottom, this.Scale(radius), this.Scale(radius));
        _ = SelectObject(hdc, oldPen);
        _ = SelectObject(hdc, oldBrush);
        _ = DeleteObject(pen);
        _ = DeleteObject(brush);
    }

    private int Scale(int logical) => (int)Math.Round(logical * (dpi / 96.0));

    private RECT Area(Box box) => new()
    {
        left = this.Scale(box.X),
        top = this.Scale(box.Y),
        right = this.Scale(box.X + box.Width),
        bottom = this.Scale(box.Y + box.Height),
    };
}
