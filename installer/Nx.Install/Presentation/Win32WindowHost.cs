// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.Versioning;
using Nx.UI.Core.Branding;
using static Nx.Install.Presentation.Win32;

namespace Nx.Install.Presentation;

/// <summary>What the installer's windows do alike: creation, scaling, centring, focus, the message loop and painting.</summary>
[SupportedOSPlatform("windows")]
internal static class Win32WindowHost
{
    internal static string WindowTitle => $"{ClientBrand.DisplayName} Installer";

    internal static int Scale(int logical, uint dpi) => (int)Math.Round(logical * (dpi / 96.0));

    internal static bool TryFocusWindow(string className)
    {
        nint existing = FindWindowW(className, null);
        if (existing == 0)
        {
            return false;
        }

        _ = ShowWindow(existing, SwRestore);
        _ = SetForegroundWindow(existing);
        return true;
    }

    internal static unsafe nint CreateCentredWindow(
        string className,
        uint style,
        int logicalWidth,
        int logicalHeight,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> wndProc,
        nint background,
        out nint brandIcon,
        Action<nint, nint>? createChildren = null)
    {
        nint hInstance = GetModuleHandleW(null);

        brandIcon = LoadImageW(hInstance, 32512, 1, 0, 0, 0x00008040);
        if (brandIcon == 0)
        {
            brandIcon = LoadImageW(hInstance, 1, 1, 0, 0, 0x00008040);
        }

        fixed (char* pClassName = className)
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = wndProc,
                hInstance = hInstance,
                hIcon = brandIcon,
                hIconSm = brandIcon,
                hCursor = LoadCursorW(0, 32512),
                hbrBackground = background,
                lpszClassName = pClassName,
            };

            _ = RegisterClassExW(&wc);
        }

        uint dpi = 96;
        int width = Scale(logicalWidth, dpi);
        int height = Scale(logicalHeight, dpi);

        RECT workArea;
        int x = 100;
        int y = 100;
        if (SystemParametersInfoW(SpiGetWorkArea, 0, &workArea, 0) != 0)
        {
            x = workArea.left + Math.Max(0, (workArea.right - workArea.left - width) / 2);
            y = workArea.top + Math.Max(0, (workArea.bottom - workArea.top - height) / 2);
        }

        nint hwnd = CreateWindowExW(
            0,
            className,
            WindowTitle,
            style,
            x,
            y,
            width,
            height,
            0,
            0,
            hInstance,
            0);

        if (hwnd != 0)
        {
            int cornerPref = DwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, &cornerPref, sizeof(int));

            createChildren?.Invoke(hwnd, hInstance);

            uint actualDpi = GetDpiForWindow(hwnd);
            if (actualDpi > 0 && actualDpi != 96)
            {
                int scaledW = Scale(logicalWidth, actualDpi);
                int scaledH = Scale(logicalHeight, actualDpi);
                int newX = workArea.right > workArea.left
                    ? workArea.left + Math.Max(0, (workArea.right - workArea.left - scaledW) / 2)
                    : x;
                int newY = workArea.bottom > workArea.top
                    ? workArea.top + Math.Max(0, (workArea.bottom - workArea.top - scaledH) / 2)
                    : y;
                _ = SetWindowPos(hwnd, 0, newX, newY, scaledW, scaledH, 0x0004 | 0x0010);
            }
        }

        return hwnd;
    }

    /// <summary>Pumps messages until the window closes; <paramref name="dialog"/> also gets keyboard navigation.</summary>
    internal static unsafe void RunMessageLoop(nint dialog = 0)
    {
        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            if (dialog != 0 && IsDialogMessageW(dialog, &msg) != 0)
            {
                continue;
            }

            _ = TranslateMessage(&msg);
            _ = DispatchMessageW(&msg);
        }
    }

    internal static unsafe void ApplySuggestedRect(nint hwnd, nint lParam)
    {
        RECT* suggested = (RECT*)lParam;
        _ = SetWindowPos(
            hwnd,
            0,
            suggested->left,
            suggested->top,
            suggested->right - suggested->left,
            suggested->bottom - suggested->top,
            0x0004 | 0x0014);
    }

    /// <summary>Paints on a memory surface filled with the window colour, then copies it to the screen.</summary>
    internal static unsafe void PaintBuffered(nint hwnd, Action<nint, int, int, uint> paint)
    {
        PAINTSTRUCT ps;
        nint hdc = BeginPaint(hwnd, &ps);
        if (hdc == 0)
        {
            return;
        }

        RECT client;
        _ = GetClientRect(hwnd, &client);
        int width = Math.Max(1, client.right - client.left);
        int height = Math.Max(1, client.bottom - client.top);

        nint memDc = CreateCompatibleDC(hdc);
        nint memBmp = CreateCompatibleBitmap(hdc, width, height);
        nint oldBmp = SelectObject(memDc, memBmp);

        nint bgBrush = CreateSolidBrush(SurfaceColorRef);
        _ = FillRect(memDc, &client, bgBrush);
        _ = DeleteObject(bgBrush);

        uint dpi = GetDpiForWindow(hwnd);
        paint(memDc, width, height, dpi == 0 ? 96 : dpi);

        _ = BitBlt(hdc, 0, 0, width, height, memDc, 0, 0, SrcCopy);
        _ = SelectObject(memDc, oldBmp);
        _ = DeleteObject(memBmp);
        _ = DeleteDC(memDc);
        _ = EndPaint(hwnd, &ps);
    }

    /// <summary>Draws the header icon and returns where the title starts.</summary>
    internal static int DrawBrandIcon(nint memDc, nint brandIcon, uint dpi)
    {
        int pad = Scale(24, dpi);
        if (brandIcon == 0)
        {
            return pad;
        }

        int iconSize = Scale(34, dpi);
        _ = DrawIconEx(memDc, pad, Scale(20, dpi), brandIcon, iconSize, iconSize, 0, 0, 3);
        return pad + iconSize + Scale(12, dpi);
    }

    internal static nint CreateUiFont(int logicalSize, int weight, uint dpi) =>
        CreateFontW(-Scale(logicalSize, dpi), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

    internal static unsafe void DrawLine(nint hdc, string text, int left, int top, int right, int bottom)
    {
        RECT bounds = new() { left = left, top = top, right = right, bottom = bottom };
        _ = DrawTextW(hdc, text, -1, &bounds, DtLeft | DtSingleLine | DtEndEllipsis);
    }
}
