// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Domain;
using Nx.UI.Core.Branding;

namespace Nx.Install.Presentation;

/// <summary>Double-buffered, Per-Monitor DPI-aware Windows 11 Win32 progress window.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsProgressWindow
{
    private const uint WsOverlapped = 0x00000000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsVisible = 0x10000000;
    private const uint WmDestroy = 0x0002;
    private const uint WmPaint = 0x000F;
    private const uint WmClose = 0x0010;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmAppUpdate = 0x8001;
    private const uint WmAppFinished = 0x8002;
    private const uint DtLeft = 0x00000000;
    private const uint DtSingleLine = 0x00000020;
    private const uint DtEndEllipsis = 0x00008000;
    private const int TransparentBkMode = 1;
    private const uint SrcCopy = 0x00CC0020;
    private const uint SpiGetWorkArea = 0x0030;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int SwRestore = 9;
    private const uint MbYesNo = 0x00000004;
    private const uint MbIconError = 0x00000010;
    private const uint MbIconQuestion = 0x00000020;
    private const uint MbIconWarning = 0x00000030;
    private const uint MbDefButton2 = 0x00000100;
    private const int IdYes = 6;
    private const uint CoinitApartmentThreaded = 2;

    private const uint AccentFallbackColorRef = 0x00FF6800;
    private const uint SurfaceColorRef = 0x00FFFFFF;
    private const uint TrackColorRef = 0x00EAEAEA;
    private const uint TextColorRef = 0x00222222;
    private const uint MutedTextColorRef = 0x00666666;
    private const uint SubtleTextColorRef = 0x00888888;

    private static readonly Lock s_stateLock = new();
    private static string s_statusText = InstallStrings.Preparing;
    private static string s_detailText = string.Empty;
    private static double s_progress;
    private static string? s_errorMessage;
    private static int s_exitCode;
    private static bool s_workCompleted;
    private static nint s_hwnd;
    private static nint s_brandIcon;
    private static uint s_brandAccentColorRef = AccentFallbackColorRef;
    private static CancellationTokenSource? s_cts;
    private static Win32TaskbarProgress? s_taskbar;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background setup worker exceptions are surfaced in the Win32 setup dialog.")]
    internal static int Run(Func<IProgress<InstallProgress>, CancellationToken, Task> work)
    {
        _ = CoInitializeEx(0, CoinitApartmentThreaded);
        try
        {
            s_brandAccentColorRef = Win32ColorParser.ParseColorRef(ClientBrand.ThemeColorHex, AccentFallbackColorRef);
            s_exitCode = 0;
            s_errorMessage = null;
            s_progress = 0d;
            s_statusText = InstallStrings.Preparing;
            s_detailText = string.Empty;
            s_workCompleted = false;

            s_hwnd = CreateMainWindow();
            if (s_hwnd == 0)
            {
                return 1;
            }

            using Win32TaskbarProgress taskbar = new();
            s_taskbar = taskbar;

            using CancellationTokenSource cts = new();
            s_cts = cts;
            Progress<InstallProgress> progress = new(static update =>
            {
                lock (s_stateLock)
                {
                    s_statusText = update.StatusText;
                    s_detailText = update.DetailText;
                    s_progress = Math.Clamp(update.Progress, 0d, 1d);
                }

                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppUpdate, 0, 0);
                }
            });

            _ = Task.Run(async () =>
            {
                try
                {
                    await work(progress, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    s_exitCode = 1;
                }
                catch (Exception ex)
                {
                    s_exitCode = 1;
                    string friendly = InstallStrings.FormatError(ex, ClientBrand.DisplayName);
                    lock (s_stateLock)
                    {
                        s_errorMessage = friendly;
                        s_statusText = friendly;
                        s_detailText = string.Empty;
                    }
                }
                finally
                {
                    s_workCompleted = true;
                    if (s_hwnd != 0)
                    {
                        _ = PostMessageW(s_hwnd, WmAppFinished, 0, 0);
                    }
                }
            }, CancellationToken.None);

            RunMessageLoop();
            cts.Cancel();
            s_cts = null;
            s_taskbar = null;
            return s_exitCode;
        }
        finally
        {
            CoUninitialize();
        }
    }

    internal static void FocusExistingWindow()
    {
        nint existing = FindWindowW(GetWindowClassName(), null);
        if (existing != 0)
        {
            _ = ShowWindow(existing, SwRestore);
            _ = SetForegroundWindow(existing);
        }
    }

    internal static bool ConfirmUninstall()
    {
        int result = MessageBoxW(
            0,
            InstallStrings.UninstallConfirmMessage(ClientBrand.DisplayName),
            $"{ClientBrand.DisplayName} Installer",
            MbYesNo | MbIconQuestion | MbDefButton2);
        return result == IdYes;
    }

    private static string GetWindowClassName() => $"NxInstallWindow_{ClientBrand.Slug}";

    private static unsafe nint CreateMainWindow()
    {
        nint hInstance = GetModuleHandleW(null);
        string className = GetWindowClassName();
        string windowTitle = $"{ClientBrand.DisplayName} Installer";

        s_brandIcon = LoadImageW(hInstance, 32512, 1, 0, 0, 0x00008040);
        if (s_brandIcon == 0)
        {
            s_brandIcon = LoadImageW(hInstance, 1, 1, 0, 0, 0x00008040);
        }

        fixed (char* pClassName = className)
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = hInstance,
                hIcon = s_brandIcon,
                hIconSm = s_brandIcon,
                hCursor = LoadCursorW(0, 32512),
                hbrBackground = CreateSolidBrush(SurfaceColorRef),
                lpszClassName = pClassName,
            };

            _ = RegisterClassExW(&wc);
        }

        uint dpi = 96;
        int width = Scale(500, dpi);
        int height = Scale(215, dpi);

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
            windowTitle,
            WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsVisible,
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

            uint actualDpi = GetDpiForWindow(hwnd);
            if (actualDpi > 0 && actualDpi != 96)
            {
                int scaledW = Scale(500, actualDpi);
                int scaledH = Scale(215, actualDpi);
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

    private static unsafe void RunMessageLoop()
    {
        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            _ = TranslateMessage(&msg);
            _ = DispatchMessageW(&msg);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmEraseBkgnd:
                return 1;

            case WmDpiChanged:
                if (lParam != 0)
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
                    _ = InvalidateRect(hwnd, null, bErase: 0);
                }
                return 0;

            case WmAppUpdate:
                double progress;
                lock (s_stateLock)
                {
                    progress = s_progress;
                }

                s_taskbar?.SetProgress(hwnd, progress);
                _ = InvalidateRect(hwnd, null, bErase: 0);
                return 0;

            case WmAppFinished:
                _ = InvalidateRect(hwnd, null, bErase: 0);
                string? error;
                lock (s_stateLock)
                {
                    error = s_errorMessage;
                }

                if (!string.IsNullOrEmpty(error))
                {
                    s_taskbar?.SetError(hwnd);
                    _ = MessageBoxW(hwnd, error, $"{ClientBrand.DisplayName} Installer", MbIconError);
                }
                else
                {
                    s_taskbar?.Clear(hwnd);
                }

                _ = DestroyWindow(hwnd);
                return 0;

            case WmClose:
                if (!s_workCompleted)
                {
                    int choice = MessageBoxW(
                        hwnd,
                        InstallStrings.CancelConfirmMessage,
                        $"{ClientBrand.DisplayName} Installer",
                        MbYesNo | MbIconWarning | MbDefButton2);
                    if (choice != IdYes)
                    {
                        return 0;
                    }

                    s_cts?.Cancel();
                }

                _ = DestroyWindow(hwnd);
                return 0;

            case WmPaint:
                PaintWindow(hwnd);
                return 0;

            case WmDestroy:
                s_hwnd = 0;
                PostQuitMessage(0);
                return 0;

            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static unsafe void PaintWindow(nint hwnd)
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

        string statusText;
        string detailText;
        double progress;
        lock (s_stateLock)
        {
            statusText = s_statusText;
            detailText = s_detailText;
            progress = s_progress;
        }

        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        int pad = Scale(24, dpi);
        int iconSize = Scale(34, dpi);
        int titleLeft = s_brandIcon != 0 ? pad + iconSize + Scale(12, dpi) : pad;

        if (s_brandIcon != 0)
        {
            _ = DrawIconEx(memDc, pad, Scale(20, dpi), s_brandIcon, iconSize, iconSize, 0, 0, 3);
        }

        _ = SetBkMode(memDc, TransparentBkMode);

        nint titleFont = CreateFontW(-Scale(20, dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint bodyFont = CreateFontW(-Scale(14, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint detailFont = CreateFontW(-Scale(12, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        nint oldFont = SelectObject(memDc, titleFont);
        _ = SetTextColor(memDc, TextColorRef);
        RECT titleRect = new() { left = titleLeft, top = Scale(24, dpi), right = client.right - pad, bottom = Scale(56, dpi) };
        _ = DrawTextW(memDc, ClientBrand.DisplayName, -1, &titleRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, bodyFont);
        _ = SetTextColor(memDc, MutedTextColorRef);
        RECT statusRect = new() { left = pad, top = Scale(70, dpi), right = client.right - pad, bottom = Scale(96, dpi) };
        _ = DrawTextW(memDc, statusText, -1, &statusRect, DtLeft | DtSingleLine | DtEndEllipsis);

        if (!string.IsNullOrEmpty(detailText))
        {
            _ = SelectObject(memDc, detailFont);
            _ = SetTextColor(memDc, SubtleTextColorRef);
            RECT detailRect = new() { left = pad, top = Scale(98, dpi), right = client.right - pad, bottom = Scale(118, dpi) };
            _ = DrawTextW(memDc, detailText, -1, &detailRect, DtLeft | DtSingleLine | DtEndEllipsis);
        }

        int barTop = Scale(128, dpi);
        int barBottom = Scale(140, dpi);
        int barRadius = Scale(6, dpi);
        nint trackPen = CreatePen(0, 1, TrackColorRef);
        nint trackBrush = CreateSolidBrush(TrackColorRef);
        nint oldPen = SelectObject(memDc, trackPen);
        nint oldBrush = SelectObject(memDc, trackBrush);
        _ = RoundRect(memDc, pad, barTop, client.right - pad, barBottom, barRadius, barRadius);

        int fillWidth = (int)Math.Round((client.right - pad - pad) * Math.Clamp(progress, 0d, 1d));
        if (fillWidth > 0)
        {
            nint accentPen = CreatePen(0, 1, s_brandAccentColorRef);
            nint accentBrush = CreateSolidBrush(s_brandAccentColorRef);
            _ = SelectObject(memDc, accentPen);
            _ = SelectObject(memDc, accentBrush);
            _ = RoundRect(memDc, pad, barTop, pad + Math.Max(fillWidth, barRadius), barBottom, barRadius, barRadius);
            _ = SelectObject(memDc, oldPen);
            _ = SelectObject(memDc, oldBrush);
            _ = DeleteObject(accentPen);
            _ = DeleteObject(accentBrush);
        }
        else
        {
            _ = SelectObject(memDc, oldPen);
            _ = SelectObject(memDc, oldBrush);
        }

        _ = DeleteObject(trackPen);
        _ = DeleteObject(trackBrush);
        _ = SelectObject(memDc, oldFont);
        _ = DeleteObject(titleFont);
        _ = DeleteObject(bodyFont);
        _ = DeleteObject(detailFont);

        _ = BitBlt(hdc, 0, 0, width, height, memDc, 0, 0, SrcCopy);
        _ = SelectObject(memDc, oldBmp);
        _ = DeleteObject(memBmp);
        _ = DeleteDC(memDc);
        _ = EndPaint(hwnd, &ps);
    }

    private static int Scale(int logical, uint dpi) => (int)Math.Round(logical * (dpi / 96.0));

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public fixed byte rgbReserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? lpModuleName);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

    [LibraryImport("user32.dll")]
    private static partial nint LoadImageW(nint hInst, nint name, uint type, int cx, int cy, uint fuLoad);

    [LibraryImport("user32.dll")]
    private static partial int DrawIconEx(nint hdc, int xLeft, int yTop, nint hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, nint hbrFlickerFreeDraw, uint diFlags);

    [LibraryImport("user32.dll")]
    private static unsafe partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int SystemParametersInfoW(uint uiAction, uint uiParam, RECT* pvParam, uint fWinIni);

    [LibraryImport("dwmapi.dll")]
    private static unsafe partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, int* pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetMessageW(MSG* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    private static unsafe partial int TranslateMessage(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static unsafe partial nint DispatchMessageW(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int InvalidateRect(nint hWnd, RECT* lpRect, int bErase);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClientRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    private static unsafe partial nint BeginPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll")]
    private static unsafe partial int EndPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int DrawTextW(nint hdc, string lpchText, int cchText, RECT* lprc, uint format);

    [LibraryImport("user32.dll")]
    private static unsafe partial int FillRect(nint hDC, RECT* lprc, nint hbr);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreatePen(int iStyle, int cWidth, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial int RoundRect(nint hdc, int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    private static partial int SetBkMode(nint hdc, int mode);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetTextColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        string pszFaceName);
}
