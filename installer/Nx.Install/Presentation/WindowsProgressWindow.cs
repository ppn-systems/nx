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
using static Nx.Install.Presentation.Win32;
using static Nx.Install.Presentation.Win32WindowHost;

namespace Nx.Install.Presentation;

/// <summary>Double-buffered, Per-Monitor DPI-aware Windows 11 Win32 progress window.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsProgressWindow
{
    private const uint WmAppUpdate = 0x8001;
    private const uint WmAppFinished = 0x8002;
    private const uint MbYesNo = 0x00000004;
    private const uint MbIconError = 0x00000010;
    private const uint MbIconQuestion = 0x00000020;
    private const uint MbIconWarning = 0x00000030;
    private const uint MbDefButton2 = 0x00000100;
    private const int IdYes = 6;

    private const uint AccentFallbackColorRef = 0x00FF6800;
    private const uint TrackColorRef = 0x00EAEAEA;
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

    internal static void FocusExistingWindow() => _ = TryFocusWindow(GetWindowClassName());

    internal static bool ConfirmUninstall()
    {
        int result = MessageBoxW(
            0,
            InstallStrings.UninstallConfirmMessage(ClientBrand.DisplayName),
            WindowTitle,
            MbYesNo | MbIconQuestion | MbDefButton2);
        return result == IdYes;
    }

    private static string GetWindowClassName() => $"NxInstallWindow_{ClientBrand.Slug}";

    private static unsafe nint CreateMainWindow() => CreateCentredWindow(
        GetWindowClassName(),
        WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsVisible,
        500,
        215,
        &WndProc,
        CreateSolidBrush(SurfaceColorRef),
        out s_brandIcon);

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
                    ApplySuggestedRect(hwnd, lParam);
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
                    _ = MessageBoxW(hwnd, error, WindowTitle, MbIconError);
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
                        WindowTitle,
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

    private static void PaintWindow(nint hwnd) => PaintBuffered(hwnd, PaintContent);

    private static void PaintContent(nint memDc, int width, int height, uint dpi)
    {
        string statusText;
        string detailText;
        double progress;
        lock (s_stateLock)
        {
            statusText = s_statusText;
            detailText = s_detailText;
            progress = s_progress;
        }

        int pad = Scale(24, dpi);
        int right = width - pad;
        int titleLeft = DrawBrandIcon(memDc, s_brandIcon, dpi);

        _ = SetBkMode(memDc, TransparentBkMode);

        nint titleFont = CreateUiFont(20, 600, dpi);
        nint bodyFont = CreateUiFont(14, 400, dpi);
        nint detailFont = CreateUiFont(12, 400, dpi);

        nint oldFont = SelectObject(memDc, titleFont);
        _ = SetTextColor(memDc, TextColorRef);
        DrawLine(memDc, ClientBrand.DisplayName, titleLeft, Scale(24, dpi), right, Scale(56, dpi));

        _ = SelectObject(memDc, bodyFont);
        _ = SetTextColor(memDc, MutedTextColorRef);
        DrawLine(memDc, statusText, pad, Scale(70, dpi), right, Scale(96, dpi));

        if (!string.IsNullOrEmpty(detailText))
        {
            _ = SelectObject(memDc, detailFont);
            _ = SetTextColor(memDc, SubtleTextColorRef);
            DrawLine(memDc, detailText, pad, Scale(98, dpi), right, Scale(118, dpi));
        }

        int barTop = Scale(128, dpi);
        int barBottom = Scale(140, dpi);
        int barRadius = Scale(6, dpi);
        nint trackPen = CreatePen(0, 1, TrackColorRef);
        nint trackBrush = CreateSolidBrush(TrackColorRef);
        nint oldPen = SelectObject(memDc, trackPen);
        nint oldBrush = SelectObject(memDc, trackBrush);
        _ = RoundRect(memDc, pad, barTop, right, barBottom, barRadius, barRadius);

        int fillWidth = (int)Math.Round((right - pad) * Math.Clamp(progress, 0d, 1d));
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
    }
}
