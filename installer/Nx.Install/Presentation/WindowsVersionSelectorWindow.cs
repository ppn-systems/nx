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
using static Nx.Install.Presentation.Win32;
using static Nx.Install.Presentation.Win32WindowHost;

namespace Nx.Install.Presentation;

/// <summary>Per-Monitor DPI-aware Windows 11 Win32 dialog for selecting a release version and installation scope.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsVersionSelectorWindow
{
    private const uint WsClipChildren = 0x02000000;
    private const uint WsChild = 0x40000000;
    private const uint WsTabStop = 0x00010000;
    private const uint WsGroup = 0x00020000;
    private const uint WsVScroll = 0x00200000;

    private const uint CbsDropDownList = 0x0003;
    private const uint BsPushButton = 0x0000;
    private const uint BsDefPushButton = 0x0001;
    private const uint BsAutoRadioButton = 0x0009;

    private const uint WmSetFont = 0x0030;
    private const uint WmCommand = 0x0111;
    private const uint WmCtlColorStatic = 0x0138;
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

    private const uint IccStandardClasses = 0x00004000;

    private const uint FooterColorRef = 0x00F7F7F7;
    private const uint DividerColorRef = 0x00E5E5E5;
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
            RunMessageLoop(s_hwnd);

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

    internal static bool TryFocusExistingWindow() => TryFocusWindow(GetWindowClassName());

    private static string GetWindowClassName() => $"NxInstallSelector_{ClientBrand.Slug}";

    private static unsafe nint CreateMainWindow()
    {
        s_surfaceBrush = CreateSolidBrush(SurfaceColorRef);
        nint hwnd = CreateCentredWindow(
            GetWindowClassName(),
            WsOverlapped | WsCaption | WsSysMenu | WsMinimizeBox | WsClipChildren | WsVisible,
            LogicalWidth,
            LogicalHeight,
            &WndProc,
            s_surfaceBrush,
            out s_brandIcon,
            CreateChildControls);

        if (hwnd != 0)
        {
            LayoutControls(hwnd, GetDpiForWindow(hwnd));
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
        s_controlFont = CreateUiFont(13, 400, dpi);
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
                    ApplySuggestedRect(hwnd, lParam);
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

    private static void PaintWindow(nint hwnd) => PaintBuffered(hwnd, PaintContent);

    private static unsafe void PaintContent(nint memDc, int width, int height, uint dpi)
    {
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
        int right = width - pad;
        int titleLeft = DrawBrandIcon(memDc, s_brandIcon, dpi);

        _ = SetBkMode(memDc, TransparentBkMode);

        string statusHint;
        bool hasError;
        lock (s_stateLock)
        {
            statusHint = s_statusHint;
            hasError = s_hasError;
        }

        nint titleFont = CreateUiFont(19, 600, dpi);
        nint sectionFont = CreateUiFont(13, 600, dpi);
        nint hintFont = CreateUiFont(12, 400, dpi);

        nint oldFont = SelectObject(memDc, titleFont);
        _ = SetTextColor(memDc, TextColorRef);
        DrawLine(memDc, ClientBrand.DisplayName, titleLeft, Scale(16, dpi), right, Scale(40, dpi));

        _ = SelectObject(memDc, hintFont);
        _ = SetTextColor(memDc, MutedTextColorRef);
        DrawLine(memDc, InstallStrings.SelectVersionSubtitle, titleLeft, Scale(41, dpi), right, Scale(60, dpi));

        _ = SelectObject(memDc, sectionFont);
        _ = SetTextColor(memDc, TextColorRef);
        DrawLine(memDc, InstallStrings.VersionLabel, pad, Scale(88, dpi), right, Scale(108, dpi));

        _ = SelectObject(memDc, hintFont);
        _ = SetTextColor(memDc, hasError ? ErrorTextColorRef : MutedTextColorRef);
        DrawLine(memDc, statusHint, pad, Scale(145, dpi), right, Scale(165, dpi));

        _ = SelectObject(memDc, sectionFont);
        _ = SetTextColor(memDc, TextColorRef);
        DrawLine(memDc, InstallStrings.ScopeLabel, pad, Scale(174, dpi), right, Scale(194, dpi));

        _ = SelectObject(memDc, oldFont);
        _ = DeleteObject(titleFont);
        _ = DeleteObject(sectionFont);
        _ = DeleteObject(hintFont);
    }
}
