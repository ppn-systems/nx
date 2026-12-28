// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;

namespace Nx.Setup;

/// <summary>Minimal zero-dependency Win32 GDI progress window for the standalone brand installer.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsSetupWindow
{
    private const uint WsOverlapped = 0x00000000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsVisible = 0x10000000;
    private const int CwUseDefault = unchecked((int)0x80000000);
    private const uint WmDestroy = 0x0002;
    private const uint WmPaint = 0x000F;
    private const uint WmAppUpdate = 0x8001;
    private const uint WmAppFinished = 0x8002;
    private const uint DtLeft = 0x00000000;
    private const uint DtSingleLine = 0x00000020;
    private const uint DtEndEllipsis = 0x00008000;
    private const int TransparentBkMode = 1;
    private const uint AccentFallbackColorRef = 0x00FF6800; // BGR for default blue
    private const uint SurfaceColorRef = 0x00FFFFFF;
    private const uint TrackColorRef = 0x00EAEAEA;
    private const uint TextColorRef = 0x00222222;
    private const uint MutedTextColorRef = 0x00666666;

    private static readonly Lock s_stateLock = new();
    private static string s_statusText = "Preparing...";
    private static double s_progress;
    private static string? s_errorMessage;
    private static int s_exitCode;
    private static nint s_hwnd;
    private static uint s_brandAccentColorRef = AccentFallbackColorRef;

    internal static int Run(Func<IProgress<(string Message, double Progress)>, CancellationToken, Task> work)
    {
        s_brandAccentColorRef = Win32ColorParser.ParseColorRef(ClientBrand.ThemeColorHex, AccentFallbackColorRef);
        s_exitCode = 0;
        s_errorMessage = null;
        s_progress = 0d;

        s_hwnd = CreateMainWindow();
        if (s_hwnd == 0)
        {
            return 1;
        }

        using CancellationTokenSource cts = new();
        Progress<(string Message, double Progress)> progress = new(static update =>
        {
            lock (s_stateLock)
            {
                s_statusText = update.Message;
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
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                s_exitCode = 1;
                lock (s_stateLock)
                {
                    s_errorMessage = ex.Message;
                    s_statusText = ex.Message;
                }
            }
            finally
            {
                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppFinished, 0, 0);
                }
            }
        }, CancellationToken.None);

        RunMessageLoop();
        cts.Cancel();
        return s_exitCode;
    }

    private static unsafe nint CreateMainWindow()
    {
        nint hInstance = GetModuleHandleW(null);
        string className = $"NxSetupWindow_{ClientBrand.Slug}";
        string windowTitle = $"{ClientBrand.DisplayName} Setup";

        fixed (char* pClassName = className)
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = hInstance,
                hCursor = LoadCursorW(0, 32512),
                hbrBackground = CreateSolidBrush(SurfaceColorRef),
                lpszClassName = pClassName,
            };

            _ = RegisterClassExW(&wc);
        }

        const int width = 460;
        const int height = 190;
        return CreateWindowExW(
            0,
            className,
            windowTitle,
            WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsVisible,
            CwUseDefault,
            CwUseDefault,
            width,
            height,
            0,
            0,
            hInstance,
            0);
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
            case WmAppUpdate:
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
                    _ = MessageBoxW(hwnd, error, $"{ClientBrand.DisplayName} Setup", 0x00000010);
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

        nint bgBrush = CreateSolidBrush(SurfaceColorRef);
        _ = FillRect(hdc, &client, bgBrush);
        _ = DeleteObject(bgBrush);

        string statusText;
        double progress;
        lock (s_stateLock)
        {
            statusText = s_statusText;
            progress = s_progress;
        }

        _ = SetBkMode(hdc, TransparentBkMode);

        nint titleFont = CreateFontW(-20, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint bodyFont = CreateFontW(-14, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        nint oldFont = SelectObject(hdc, titleFont);
        _ = SetTextColor(hdc, TextColorRef);
        RECT titleRect = new() { left = 24, top = 22, right = client.right - 24, bottom = 52 };
        _ = DrawTextW(hdc, ClientBrand.DisplayName, -1, &titleRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(hdc, bodyFont);
        _ = SetTextColor(hdc, MutedTextColorRef);
        RECT statusRect = new() { left = 24, top = 58, right = client.right - 24, bottom = 84 };
        _ = DrawTextW(hdc, statusText, -1, &statusRect, DtLeft | DtSingleLine | DtEndEllipsis);

        RECT trackRect = new() { left = 24, top = 100, right = client.right - 24, bottom = 112 };
        nint trackBrush = CreateSolidBrush(TrackColorRef);
        _ = FillRect(hdc, &trackRect, trackBrush);
        _ = DeleteObject(trackBrush);

        int fillWidth = (int)Math.Round((trackRect.right - trackRect.left) * Math.Clamp(progress, 0d, 1d));
        if (fillWidth > 0)
        {
            RECT fillRect = new() { left = trackRect.left, top = trackRect.top, right = trackRect.left + fillWidth, bottom = trackRect.bottom };
            nint accentBrush = CreateSolidBrush(s_brandAccentColorRef);
            _ = FillRect(hdc, &fillRect, accentBrush);
            _ = DeleteObject(accentBrush);
        }

        _ = SelectObject(hdc, oldFont);
        _ = DeleteObject(titleFont);
        _ = DeleteObject(bodyFont);
        _ = EndPaint(hwnd, &ps);
    }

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

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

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
    private static partial nint CreateSolidBrush(uint color);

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
