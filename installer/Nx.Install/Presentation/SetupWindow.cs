// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using Nx.Install.Domain;
using static Nx.Install.Presentation.Win32;

namespace Nx.Install.Presentation;

/// <summary>The installer's one window: it paints the model's controls at the screen's scale and passes input back.</summary>
[SupportedOSPlatform("windows")]
internal sealed class SetupWindow : IDisposable
{
    private const uint Style = WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsVisible;
    private const int HeaderHeight = 76;
    private const int FooterTop = 396;

    private static SetupWindow? s_current;

    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly string _brandColor;
    private readonly string _title;
    private WizardModel? _model;
    private SetupTheme _theme;
    private Win32TaskbarProgress? _taskbar;
    private nint _hwnd;
    private nint _icon;

    internal SetupWindow(BrandInstallProfile brand)
    {
        _brandColor = brand.ThemeColorHex;
        _title = brand.DisplayName + " Installer";
        _theme = SetupTheme.Create(IsDarkMode(), _brandColor);
    }

    internal static string ClassName(string brandSlug) => "PPNSystems.Install." + brandSlug;

    internal static void FocusExisting(string brandSlug)
    {
        nint existing = FindWindowW(ClassName(brandSlug), null);
        if (existing != 0)
        {
            _ = ShowWindow(existing, SwRestore);
            _ = SetForegroundWindow(existing);
        }
    }

    public void Dispose()
    {
        _taskbar?.Dispose();
        _taskbar = null;
    }

    /// <summary>Runs <paramref name="action"/> on the window's thread.</summary>
    internal void Post(Action action)
    {
        _posted.Enqueue(action);
        _ = PostMessageW(_hwnd, WmApp, 0, 0);
    }

    /// <summary>Shows the window until it closes and returns the model's exit code.</summary>
    internal unsafe int Run(string brandSlug, WizardModel model)
    {
        _model = model;
        s_current = this;
        _ = CoInitializeEx(0, CoinitApartmentThreaded);
        try
        {
            if (!this.Create(ClassName(brandSlug)))
            {
                throw new InvalidOperationException($"Windows error {Marshal.GetLastPInvokeError()}.");
            }

            _taskbar = new Win32TaskbarProgress();
            model.Changed += this.OnChanged;
            model.CloseRequested += () => _ = DestroyWindow(_hwnd);
            model.Start();

            MSG msg;
            while (GetMessageW(&msg, 0, 0, 0) > 0)
            {
                _ = TranslateMessage(&msg);
                _ = DispatchMessageW(&msg);
            }

            return model.ExitCode;
        }
        finally
        {
            this.Dispose();
            CoUninitialize();
            s_current = null;
        }
    }

    /// <summary>A menu under <paramref name="anchor"/>; returns -1 when nothing was chosen.</summary>
    internal unsafe int ChooseFromMenu(IReadOnlyList<string> items, int selected, Box anchor)
    {
        nint menu = CreatePopupMenu();
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                _ = AppendMenuW(menu, i == selected ? MfChecked : 0, i + 1, items[i]);
            }

            uint dpi = this.Dpi();
            POINT point = new() { x = Scale(anchor.X, dpi), y = Scale(anchor.Y + anchor.Height, dpi) };
            _ = ClientToScreen(_hwnd, &point);
            return TrackPopupMenuEx(menu, TpmReturnCmd, point.x, point.y, _hwnd, 0) - 1;
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    private static int Scale(int logical, uint dpi) => (int)Math.Round(logical * (dpi / 96.0));

    private static bool IsDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or System.IO.IOException)
        {
            return false;
        }
    }

    private uint Dpi()
    {
        uint dpi = GetDpiForWindow(_hwnd);
        return dpi == 0 ? 96 : dpi;
    }

    private unsafe bool Create(string className)
    {
        nint instance = GetModuleHandleW(null);
        _icon = LoadImageW(instance, 32512, 1, 0, 0, 0x00008040);
        fixed (char* name = className)
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WindowProc,
                hInstance = instance,
                hIcon = _icon,
                hIconSm = _icon,
                hCursor = LoadCursorW(0, 32512),
                lpszClassName = name,
            };
            _ = RegisterClassExW(&wc);
        }

        uint dpi = GetDpiForSystem();
        RECT frame = new() { right = Scale(WizardModel.Width, dpi), bottom = Scale(WizardModel.Height, dpi) };
        _ = AdjustWindowRectExForDpi(&frame, Style, 0, 0, dpi);
        int width = frame.right - frame.left;
        int height = frame.bottom - frame.top;
        RECT work;
        _ = SystemParametersInfoW(SpiGetWorkArea, 0, &work, 0);
        _hwnd = CreateWindowExW(
            0,
            className,
            _title,
            Style,
            work.left + Math.Max(0, (work.right - work.left - width) / 2),
            work.top + Math.Max(0, (work.bottom - work.top - height) / 2),
            width,
            height,
            0,
            0,
            instance,
            0);
        if (_hwnd == 0)
        {
            return false;
        }

        this.ApplyFrameTheme();
        _ = SetForegroundWindow(_hwnd);
        return true;
    }

    private unsafe void ApplyFrameTheme()
    {
        int dark = _theme.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaUseImmersiveDarkMode, &dark, sizeof(int));
        int corner = DwmwcpRound;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaWindowCornerPreference, &corner, sizeof(int));
    }

    private unsafe void Invalidate() => _ = InvalidateRect(_hwnd, null, 0);

    private void OnChanged()
    {
        WizardControl? bar = _model!.Controls.FirstOrDefault(static c => c.Kind == ControlKind.Progress);
        if (bar is not null)
        {
            _taskbar?.SetProgress(_hwnd, bar.Value);
        }
        else if (_model.ExitCode == 1)
        {
            _taskbar?.SetError(_hwnd);
        }
        else
        {
            _taskbar?.Clear(_hwnd);
        }

        this.Invalidate();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam) =>
        s_current is { _hwnd: not 0 } window
            ? window.Handle(hwnd, msg, wParam, lParam)
            : DefWindowProcW(hwnd, msg, wParam, lParam);

    private unsafe nint Handle(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        WizardModel model = _model!;
        switch (msg)
        {
            case WmEraseBkgnd:
                return 1;
            case WmPaint:
                this.Paint(model);
                return 0;
            case WmApp:
                while (_posted.TryDequeue(out Action? action))
                {
                    action();
                }

                return 0;
            case WmKeyDown:
                SetupKey? key = (int)wParam switch
                {
                    0x09 => SetupKey.Tab,
                    0x20 => SetupKey.Space,
                    0x0D => SetupKey.Enter,
                    0x1B => SetupKey.Escape,
                    0x25 or 0x26 => SetupKey.Up,
                    0x27 or 0x28 => SetupKey.Down,
                    _ => null,
                };
                if (key is { } pressed)
                {
                    model.KeyDown(pressed, shift: GetKeyState(0x10) < 0);
                }

                return 0;
            case WmLButtonUp:
                uint dpi = this.Dpi();
                int x = (int)((short)(lParam & 0xFFFF) * 96 / dpi);
                int y = (int)((short)((lParam >> 16) & 0xFFFF) * 96 / dpi);
                if (model.Controls.FirstOrDefault(c => c.Focusable && c.Bounds.Contains(x, y)) is { } hit)
                {
                    model.Activate(hit.Id);
                }

                return 0;
            case WmSettingChange:
                _theme = SetupTheme.Create(IsDarkMode(), _brandColor);
                this.ApplyFrameTheme();
                this.Invalidate();
                return 0;
            case WmDpiChanged:
                RECT* suggested = (RECT*)lParam;
                _ = SetWindowPos(hwnd, 0, suggested->left, suggested->top, suggested->right - suggested->left, suggested->bottom - suggested->top, 0x0014);
                this.Invalidate();
                return 0;
            case WmClose:
                model.RequestClose();
                return 0;
            case WmDestroy:
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private unsafe void Paint(WizardModel model)
    {
        PAINTSTRUCT paint;
        nint screen = BeginPaint(_hwnd, &paint);
        RECT client;
        _ = GetClientRect(_hwnd, &client);
        nint memory = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, client.right, client.bottom);
        nint previous = SelectObject(memory, bitmap);

        SetupPainter painter = new(memory, this.Dpi(), _theme);
        painter.Fill(client, _theme.Surface);
        painter.Fill(new RECT { top = Scale(FooterTop, this.Dpi()), right = client.right, bottom = client.bottom }, _theme.Footer);
        int left = 32;
        if (_icon != 0)
        {
            uint dpi = this.Dpi();
            _ = DrawIconEx(memory, Scale(left, dpi), Scale(22, dpi), _icon, Scale(36, dpi), Scale(36, dpi), 0, 0, 3);
            left += 50;
        }

        painter.Text(model.Title, new Box(left, 18, WizardModel.Width - left - 32, 28), 20, 600, _theme.Ink, DtSingleLine | DtEndEllipsis);
        painter.Text(model.Subtitle, new Box(left, 48, WizardModel.Width - left - 32, HeaderHeight - 52), 13, 400, _theme.MutedInk, DtSingleLine | DtEndEllipsis);
        foreach (WizardControl control in model.Controls)
        {
            painter.Draw(control, control.Focusable && control.Id == model.FocusedId);
        }

        _ = BitBlt(screen, 0, 0, client.right, client.bottom, memory, 0, 0, SrcCopy);
        _ = SelectObject(memory, previous);
        _ = DeleteObject(bitmap);
        _ = DeleteDC(memory);
        _ = EndPaint(_hwnd, &paint);
    }
}
