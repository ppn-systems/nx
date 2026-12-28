// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.UI.Core.Branding;

namespace Nx.Install.Presentation;

/// <summary>Per-Monitor DPI-aware Windows 11 Win32 dialog for selecting a release version and installation scope.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsVersionSelectorWindow
{
    private const uint WsOverlapped = 0x00000000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsClipChildren = 0x02000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsChild = 0x40000000;
    private const uint WsTabStop = 0x00010000;
    private const uint WsGroup = 0x00020000;
    private const uint WsVScroll = 0x00200000;

    private const uint CbsDropDownList = 0x0003;
    private const uint BsPushButton = 0x0000;
    private const uint BsDefPushButton = 0x0001;
    private const uint BsAutoRadioButton = 0x0009;

    private const uint WmDestroy = 0x0002;
    private const uint WmPaint = 0x000F;
    private const uint WmClose = 0x0010;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmSetFont = 0x0030;
    private const uint WmCommand = 0x0111;
    private const uint WmCtlColorStatic = 0x0138;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmAppCatalogLoaded = 0x8003;

    private const uint CbAddString = 0x0143;
    private const uint CbGetCurSel = 0x0147;
    private const uint CbResetContent = 0x014B;
    private const uint CbSetCurSel = 0x014E;

    private const uint BmGetCheck = 0x00F0;
    private const uint BmSetCheck = 0x00F1;
    private const uint BcmSetShield = 0x160C;
    private const int BnClicked = 0;

    private const int IdInstall = 1;
    private const int IdCancel = 2;
    private const int IdComboVersion = 101;
    private const int IdRefresh = 102;
    private const int IdScopeUser = 103;
    private const int IdScopeMachine = 104;

    private const uint DtLeft = 0x00000000;
    private const uint DtSingleLine = 0x00000020;
    private const uint DtEndEllipsis = 0x00008000;
    private const int TransparentBkMode = 1;
    private const uint SrcCopy = 0x00CC0020;
    private const uint SpiGetWorkArea = 0x0030;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int SwRestore = 9;
    private const uint IccStandardClasses = 0x00004000;
    private const uint CoinitApartmentThreaded = 2;

    private const uint SurfaceColorRef = 0x00FFFFFF;
    private const uint FooterColorRef = 0x00F7F7F7;
    private const uint DividerColorRef = 0x00E5E5E5;
    private const uint TextColorRef = 0x00222222;
    private const uint MutedTextColorRef = 0x00666666;
    private const uint ErrorTextColorRef = 0x002020C0;

    private const int LogicalWidth = 520;
    private const int LogicalHeight = 340;
    private const int LogicalFooterHeight = 58;

    private static readonly Lock s_stateLock = new();
    private static BrandInstallProfile? s_brand;
    private static IReleaseCatalog? s_releaseCatalog;
    private static Action? s_onRefreshRequested;
    private static string s_userInstallDir = string.Empty;
    private static string s_machineInstallDir = string.Empty;
    private static bool s_machineScope;
    private static bool s_isProcessElevated;
    private static bool s_isLoading;
    private static bool s_hasError;
    private static string s_statusHint = InstallStrings.LoadingVersions;
    private static IReadOnlyList<ReleasePackage> s_packages = [];
    private static string? s_preferredVersion;
    private static InstallSelection? s_selection;
    private static CancellationTokenSource? s_loadCts;

    private static nint s_hwnd;
    private static nint s_brandIcon;
    private static nint s_surfaceBrush;
    private static nint s_controlFont;
    private static nint s_comboHwnd;
    private static nint s_refreshBtnHwnd;
    private static nint s_userRadioHwnd;
    private static nint s_machineRadioHwnd;
    private static nint s_installBtnHwnd;
    private static nint s_cancelBtnHwnd;

    internal static unsafe InstallSelection? SelectRelease(
        BrandInstallProfile brand,
        IReleaseCatalog releaseCatalog,
        string initialInstallDir,
        bool initialMachineScope,
        bool isProcessElevated,
        Action? onRefreshRequested = null)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(releaseCatalog);

        _ = CoInitializeEx(0, CoinitApartmentThreaded);
        try
        {
            INITCOMMONCONTROLSEX icc = new()
            {
                dwSize = (uint)sizeof(INITCOMMONCONTROLSEX),
                dwICC = IccStandardClasses,
            };
            _ = InitCommonControlsEx(&icc);

            s_brand = brand;
            s_releaseCatalog = releaseCatalog;
            s_onRefreshRequested = onRefreshRequested;
            s_userInstallDir = InstallLayoutPolicy.GetDefaultInstallDirectory(brand.AssemblyName);
            s_machineInstallDir = InstallLayoutPolicy.GetMachineInstallDirectory(brand.AssemblyName);
            s_machineScope = initialMachineScope || InstallLayoutPolicy.IsUnderProgramFiles(initialInstallDir);
            s_isProcessElevated = isProcessElevated;
            s_isLoading = true;
            s_hasError = false;
            s_statusHint = InstallStrings.LoadingVersions;
            s_packages = [];
            s_preferredVersion = null;
            s_selection = null;

            s_hwnd = CreateMainWindow();
            if (s_hwnd == 0)
            {
                return null;
            }

            StartCatalogLoad();
            RunMessageLoop();

            CancellationTokenSource? loadCts = s_loadCts;
            s_loadCts = null;
            loadCts?.Cancel();
            loadCts?.Dispose();

            return s_selection;
        }
        finally
        {
            CoUninitialize();
        }
    }

    internal static bool TryFocusExistingWindow()
    {
        nint existing = FindWindowW(GetWindowClassName(), null);
        if (existing == 0)
        {
            return false;
        }

        _ = ShowWindow(existing, SwRestore);
        _ = SetForegroundWindow(existing);
        return true;
    }

    private static string GetWindowClassName() => $"NxInstallSelector_{ClientBrand.Slug}";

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

        s_surfaceBrush = CreateSolidBrush(SurfaceColorRef);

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
                hbrBackground = s_surfaceBrush,
                lpszClassName = pClassName,
            };

            _ = RegisterClassExW(&wc);
        }

        uint dpi = 96;
        int width = Scale(LogicalWidth, dpi);
        int height = Scale(LogicalHeight, dpi);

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
            WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsClipChildren | WsVisible,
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

            CreateChildControls(hwnd, hInstance);

            uint actualDpi = GetDpiForWindow(hwnd);
            if (actualDpi == 0)
            {
                actualDpi = 96;
            }

            if (actualDpi != 96)
            {
                int scaledW = Scale(LogicalWidth, actualDpi);
                int scaledH = Scale(LogicalHeight, actualDpi);
                int newX = workArea.right > workArea.left
                    ? workArea.left + Math.Max(0, (workArea.right - workArea.left - scaledW) / 2)
                    : x;
                int newY = workArea.bottom > workArea.top
                    ? workArea.top + Math.Max(0, (workArea.bottom - workArea.top - scaledH) / 2)
                    : y;
                _ = SetWindowPos(hwnd, 0, newX, newY, scaledW, scaledH, 0x0004 | 0x0010);
            }

            LayoutControls(hwnd, actualDpi);
            SyncControlsFromState();
        }

        return hwnd;
    }

    private static void CreateChildControls(nint hwnd, nint hInstance)
    {
        s_comboHwnd = CreateWindowExW(
            0,
            "COMBOBOX",
            string.Empty,
            WsChild | WsVisible | WsTabStop | CbsDropDownList | WsVScroll,
            0,
            0,
            100,
            200,
            hwnd,
            IdComboVersion,
            hInstance,
            0);

        s_refreshBtnHwnd = CreateWindowExW(
            0,
            "BUTTON",
            InstallStrings.RefreshButton,
            WsChild | WsVisible | WsTabStop | BsPushButton,
            0,
            0,
            80,
            28,
            hwnd,
            IdRefresh,
            hInstance,
            0);

        s_userRadioHwnd = CreateWindowExW(
            0,
            "BUTTON",
            InstallStrings.ScopeCurrentUser(s_userInstallDir),
            WsChild | WsVisible | WsTabStop | BsAutoRadioButton | WsGroup,
            0,
            0,
            400,
            22,
            hwnd,
            IdScopeUser,
            hInstance,
            0);

        s_machineRadioHwnd = CreateWindowExW(
            0,
            "BUTTON",
            InstallStrings.ScopeAllUsers(s_machineInstallDir),
            WsChild | WsVisible | BsAutoRadioButton,
            0,
            0,
            400,
            22,
            hwnd,
            IdScopeMachine,
            hInstance,
            0);

        s_installBtnHwnd = CreateWindowExW(
            0,
            "BUTTON",
            InstallStrings.InstallButton,
            WsChild | WsVisible | WsTabStop | BsDefPushButton,
            0,
            0,
            110,
            32,
            hwnd,
            IdInstall,
            hInstance,
            0);

        s_cancelBtnHwnd = CreateWindowExW(
            0,
            "BUTTON",
            InstallStrings.CancelButton,
            WsChild | WsVisible | WsTabStop | BsPushButton,
            0,
            0,
            96,
            32,
            hwnd,
            IdCancel,
            hInstance,
            0);

        _ = SendMessageW(s_userRadioHwnd, BmSetCheck, s_machineScope ? 0 : 1, 0);
        _ = SendMessageW(s_machineRadioHwnd, BmSetCheck, s_machineScope ? 1 : 0, 0);
    }

    private static unsafe void LayoutControls(nint hwnd, uint dpi)
    {
        if (dpi == 0)
        {
            dpi = 96;
        }

        RECT client;
        _ = GetClientRect(hwnd, &client);
        int width = Math.Max(1, client.right - client.left);
        int height = Math.Max(1, client.bottom - client.top);

        nint oldFont = s_controlFont;
        s_controlFont = CreateFontW(-Scale(13, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        if (oldFont != 0)
        {
            _ = DeleteObject(oldFont);
        }

        nint[] controls =
        [
            s_comboHwnd,
            s_refreshBtnHwnd,
            s_userRadioHwnd,
            s_machineRadioHwnd,
            s_installBtnHwnd,
            s_cancelBtnHwnd,
        ];
        foreach (nint control in controls)
        {
            if (control != 0)
            {
                _ = SendMessageW(control, WmSetFont, s_controlFont, 1);
            }
        }

        int pad = Scale(24, dpi);
        int refreshWidth = Scale(88, dpi);
        int gap = Scale(8, dpi);
        int comboWidth = Math.Max(Scale(180, dpi), width - (pad * 2) - refreshWidth - gap);
        int comboTop = Scale(112, dpi);
        int controlHeight = Scale(28, dpi);

        _ = MoveWindow(s_comboHwnd, pad, comboTop, comboWidth, Scale(220, dpi), 1);
        _ = MoveWindow(s_refreshBtnHwnd, pad + comboWidth + gap, comboTop, refreshWidth, controlHeight, 1);

        int radioWidth = Math.Max(Scale(200, dpi), width - (pad * 2));
        _ = MoveWindow(s_userRadioHwnd, pad, Scale(198, dpi), radioWidth, Scale(22, dpi), 1);
        _ = MoveWindow(s_machineRadioHwnd, pad, Scale(224, dpi), radioWidth, Scale(22, dpi), 1);

        int footerTop = height - Scale(LogicalFooterHeight, dpi);
        int buttonHeight = Scale(32, dpi);
        int buttonY = footerTop + Math.Max(0, (Scale(LogicalFooterHeight, dpi) - buttonHeight) / 2);
        int cancelWidth = Scale(96, dpi);
        int installWidth = Scale(120, dpi);
        int cancelX = width - pad - cancelWidth;
        int installX = cancelX - gap - installWidth;

        _ = MoveWindow(s_installBtnHwnd, installX, buttonY, installWidth, buttonHeight, 1);
        _ = MoveWindow(s_cancelBtnHwnd, cancelX, buttonY, cancelWidth, buttonHeight, 1);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Catalog discovery errors are displayed inside the version selector dialog.")]
    private static void StartCatalogLoad()
    {
        BrandInstallProfile? brand = s_brand;
        IReleaseCatalog? catalog = s_releaseCatalog;
        if (brand is null || catalog is null)
        {
            return;
        }

        CancellationTokenSource? previous = s_loadCts;
        previous?.Cancel();
        previous?.Dispose();

        CancellationTokenSource cts = new();
        s_loadCts = cts;

        lock (s_stateLock)
        {
            s_isLoading = true;
            s_hasError = false;
            s_statusHint = InstallStrings.LoadingVersions;
        }

        SyncControlsFromState();
        if (s_hwnd != 0)
        {
            unsafe
            {
                _ = InvalidateRect(s_hwnd, null, bErase: 0);
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                IReadOnlyList<ReleasePackage> packages = await catalog
                    .ListAvailableAsync(brand, cts.Token)
                    .ConfigureAwait(false);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                lock (s_stateLock)
                {
                    s_packages = packages;
                    s_isLoading = false;
                    s_hasError = packages.Count == 0;
                    s_statusHint = packages.Count > 0
                        ? InstallStrings.AvailableVersionsReady(packages.Count)
                        : InstallStrings.FormatError(new BrandPackageNotFoundException("empty"), brand.DisplayName);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                lock (s_stateLock)
                {
                    s_packages = [];
                    s_isLoading = false;
                    s_hasError = true;
                    s_statusHint = InstallStrings.FormatError(ex, brand.DisplayName);
                }
            }

            if (s_hwnd != 0 && !cts.IsCancellationRequested)
            {
                _ = PostMessageW(s_hwnd, WmAppCatalogLoaded, 0, 0);
            }
        }, CancellationToken.None);
    }

    private static void SyncControlsFromState()
    {
        bool isLoading;
        IReadOnlyList<ReleasePackage> packages;
        string? preferredVersion;
        lock (s_stateLock)
        {
            isLoading = s_isLoading;
            packages = s_packages;
            preferredVersion = s_preferredVersion;
        }

        if (s_comboHwnd != 0)
        {
            _ = SendMessageW(s_comboHwnd, CbResetContent, 0, 0);
            if (isLoading)
            {
                _ = SendMessageStringW(s_comboHwnd, CbAddString, 0, InstallStrings.LoadingVersions);
                _ = SendMessageW(s_comboHwnd, CbSetCurSel, 0, 0);
                _ = EnableWindow(s_comboHwnd, 0);
            }
            else if (packages.Count == 0)
            {
                _ = EnableWindow(s_comboHwnd, 0);
            }
            else
            {
                int selectedIndex = 0;
                for (int i = 0; i < packages.Count; i++)
                {
                    ReleasePackage pkg = packages[i];
                    string label = pkg.FormatDisplayLabel(InstallStrings.IsVietnamese, isRecommended: i == 0);
                    _ = SendMessageStringW(s_comboHwnd, CbAddString, 0, label);
                    if (!string.IsNullOrWhiteSpace(preferredVersion)
                        && string.Equals(pkg.Version, preferredVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndex = i;
                    }
                }

                _ = SendMessageW(s_comboHwnd, CbSetCurSel, selectedIndex, 0);
                _ = EnableWindow(s_comboHwnd, 1);
            }
        }

        if (s_refreshBtnHwnd != 0)
        {
            _ = EnableWindow(s_refreshBtnHwnd, isLoading ? 0 : 1);
        }

        if (s_installBtnHwnd != 0)
        {
            _ = EnableWindow(s_installBtnHwnd, (!isLoading && packages.Count > 0) ? 1 : 0);
            _ = SendMessageW(s_installBtnHwnd, BcmSetShield, 0, (!s_isProcessElevated && s_machineScope) ? 1 : 0);
        }
    }

    private static unsafe void RunMessageLoop()
    {
        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            if (s_hwnd != 0 && IsDialogMessageW(s_hwnd, &msg) != 0)
            {
                continue;
            }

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

            case WmCtlColorStatic:
                if (wParam != 0)
                {
                    _ = SetBkMode(wParam, TransparentBkMode);
                    _ = SetTextColor(wParam, TextColorRef);
                    return s_surfaceBrush;
                }
                return DefWindowProcW(hwnd, msg, wParam, lParam);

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
                    LayoutControls(hwnd, GetDpiForWindow(hwnd));
                    _ = InvalidateRect(hwnd, null, bErase: 0);
                }
                return 0;

            case WmAppCatalogLoaded:
                SyncControlsFromState();
                _ = InvalidateRect(hwnd, null, bErase: 0);
                return 0;

            case WmCommand:
                int controlId = (int)(wParam & 0xFFFF);
                int notifyCode = (int)((wParam >> 16) & 0xFFFF);
                if (notifyCode == BnClicked)
                {
                    if (controlId is IdScopeUser or IdScopeMachine)
                    {
                        s_machineScope = SendMessageW(s_machineRadioHwnd, BmGetCheck, 0, 0) == 1;
                        if (s_installBtnHwnd != 0)
                        {
                            _ = SendMessageW(s_installBtnHwnd, BcmSetShield, 0, (!s_isProcessElevated && s_machineScope) ? 1 : 0);
                        }

                        return 0;
                    }

                    if (controlId == IdRefresh)
                    {
                        int currentIndex = (int)SendMessageW(s_comboHwnd, CbGetCurSel, 0, 0);
                        lock (s_stateLock)
                        {
                            s_preferredVersion = currentIndex >= 0 && currentIndex < s_packages.Count
                                ? s_packages[currentIndex].Version
                                : s_preferredVersion;
                        }

                        s_onRefreshRequested?.Invoke();
                        StartCatalogLoad();
                        return 0;
                    }

                    if (controlId == IdInstall)
                    {
                        IReadOnlyList<ReleasePackage> packages;
                        bool isLoading;
                        lock (s_stateLock)
                        {
                            isLoading = s_isLoading;
                            packages = s_packages;
                        }

                        if (isLoading || packages.Count == 0)
                        {
                            return 0;
                        }

                        int selectedIndex = (int)SendMessageW(s_comboHwnd, CbGetCurSel, 0, 0);
                        if (selectedIndex < 0 || selectedIndex >= packages.Count)
                        {
                            selectedIndex = 0;
                        }

                        bool machineScope = SendMessageW(s_machineRadioHwnd, BmGetCheck, 0, 0) == 1;
                        string installDir = machineScope ? s_machineInstallDir : s_userInstallDir;
                        s_selection = new InstallSelection(packages[selectedIndex].Version, installDir, machineScope);
                        _ = DestroyWindow(hwnd);
                        return 0;
                    }

                    if (controlId == IdCancel)
                    {
                        s_selection = null;
                        _ = DestroyWindow(hwnd);
                        return 0;
                    }
                }
                return DefWindowProcW(hwnd, msg, wParam, lParam);

            case WmClose:
                s_selection = null;
                _ = DestroyWindow(hwnd);
                return 0;

            case WmPaint:
                PaintWindow(hwnd);
                return 0;

            case WmDestroy:
                s_loadCts?.Cancel();
                if (s_controlFont != 0)
                {
                    _ = DeleteObject(s_controlFont);
                    s_controlFont = 0;
                }

                if (s_surfaceBrush != 0)
                {
                    _ = DeleteObject(s_surfaceBrush);
                    s_surfaceBrush = 0;
                }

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

        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        int footerTop = height - Scale(LogicalFooterHeight, dpi);
        RECT footerRect = new() { left = 0, top = footerTop, right = width, bottom = height };
        nint footerBrush = CreateSolidBrush(FooterColorRef);
        _ = FillRect(memDc, &footerRect, footerBrush);
        _ = DeleteObject(footerBrush);

        nint dividerBrush = CreateSolidBrush(DividerColorRef);
        RECT headerDivider = new() { left = 0, top = Scale(74, dpi), right = width, bottom = Scale(75, dpi) };
        RECT footerDivider = new() { left = 0, top = footerTop, right = width, bottom = footerTop + 1 };
        _ = FillRect(memDc, &headerDivider, dividerBrush);
        _ = FillRect(memDc, &footerDivider, dividerBrush);
        _ = DeleteObject(dividerBrush);

        int pad = Scale(24, dpi);
        int iconSize = Scale(34, dpi);
        int titleLeft = s_brandIcon != 0 ? pad + iconSize + Scale(12, dpi) : pad;

        if (s_brandIcon != 0)
        {
            _ = DrawIconEx(memDc, pad, Scale(20, dpi), s_brandIcon, iconSize, iconSize, 0, 0, 3);
        }

        _ = SetBkMode(memDc, TransparentBkMode);

        string statusHint;
        bool hasError;
        lock (s_stateLock)
        {
            statusHint = s_statusHint;
            hasError = s_hasError;
        }

        nint titleFont = CreateFontW(-Scale(19, dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint sectionFont = CreateFontW(-Scale(13, dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint hintFont = CreateFontW(-Scale(12, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        nint oldFont = SelectObject(memDc, titleFont);
        _ = SetTextColor(memDc, TextColorRef);
        RECT titleRect = new() { left = titleLeft, top = Scale(16, dpi), right = width - pad, bottom = Scale(40, dpi) };
        _ = DrawTextW(memDc, ClientBrand.DisplayName, -1, &titleRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, hintFont);
        _ = SetTextColor(memDc, MutedTextColorRef);
        RECT subtitleRect = new() { left = titleLeft, top = Scale(41, dpi), right = width - pad, bottom = Scale(60, dpi) };
        _ = DrawTextW(memDc, InstallStrings.SelectVersionSubtitle, -1, &subtitleRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, sectionFont);
        _ = SetTextColor(memDc, TextColorRef);
        RECT versionLabelRect = new() { left = pad, top = Scale(88, dpi), right = width - pad, bottom = Scale(108, dpi) };
        _ = DrawTextW(memDc, InstallStrings.VersionLabel, -1, &versionLabelRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, hintFont);
        _ = SetTextColor(memDc, hasError ? ErrorTextColorRef : MutedTextColorRef);
        RECT hintRect = new() { left = pad, top = Scale(145, dpi), right = width - pad, bottom = Scale(165, dpi) };
        _ = DrawTextW(memDc, statusHint, -1, &hintRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, sectionFont);
        _ = SetTextColor(memDc, TextColorRef);
        RECT scopeLabelRect = new() { left = pad, top = Scale(174, dpi), right = width - pad, bottom = Scale(194, dpi) };
        _ = DrawTextW(memDc, InstallStrings.ScopeLabel, -1, &scopeLabelRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, oldFont);
        _ = DeleteObject(titleFont);
        _ = DeleteObject(sectionFont);
        _ = DeleteObject(hintFont);

        _ = BitBlt(hdc, 0, 0, width, height, memDc, 0, 0, SrcCopy);
        _ = SelectObject(memDc, oldBmp);
        _ = DeleteObject(memBmp);
        _ = DeleteDC(memDc);
        _ = EndPaint(hwnd, &ps);
    }

    private static int Scale(int logical, uint dpi) => (int)Math.Round(logical * (dpi / 96.0));

    [StructLayout(LayoutKind.Sequential)]
    private struct INITCOMMONCONTROLSEX
    {
        public uint dwSize;
        public uint dwICC;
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

    [LibraryImport("comctl32.dll")]
    private static unsafe partial int InitCommonControlsEx(INITCOMMONCONTROLSEX* lpInitCtrls);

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
    private static partial int MoveWindow(nint hWnd, int x, int y, int nWidth, int nHeight, int bRepaint);

    [LibraryImport("user32.dll")]
    private static partial int EnableWindow(nint hWnd, int bEnable);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int SystemParametersInfoW(uint uiAction, uint uiParam, RECT* pvParam, uint fWinIni);

    [LibraryImport("dwmapi.dll")]
    private static unsafe partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, int* pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetMessageW(MSG* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    private static unsafe partial int IsDialogMessageW(nint hDlg, MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static unsafe partial int TranslateMessage(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static unsafe partial nint DispatchMessageW(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SendMessageStringW(nint hWnd, uint msg, nint wParam, string lParam);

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
