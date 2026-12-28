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
using Nx.UI.Core.Branding;

namespace Nx.Setup;

/// <summary>5-step interactive Windows 11 Native AOT Win32 Setup Wizard (Language, Terms/Privacy, Version/Location, Install, Finish).</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsSetupWizardWindow
{
    private const int StepLanguage = 1;
    private const int StepTerms = 2;
    private const int StepOptions = 3;
    private const int StepInstalling = 4;
    private const int StepFinish = 5;

    private const int IdBtnBack = 1001;
    private const int IdBtnNext = 1002;
    private const int IdBtnCancel = 1003;
    private const int IdRadioVi = 1101;
    private const int IdRadioEn = 1102;
    private const int IdCheckAcceptTerms = 1202;
    private const int IdComboVersion = 1301;
    private const int IdBtnRefresh = 1302;
    private const int IdEditInstallDir = 1303;
    private const int IdBtnBrowse = 1304;
    private const int IdCheckDesktop = 1306;
    private const int IdCheckStartMenu = 1307;
    private const int IdCheckStartup = 1308;
    private const int IdRadioScopeUser = 1310;
    private const int IdRadioScopeMachine = 1311;
    private const int IdCheckLaunchNow = 1502;

    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsTabStop = 0x00010000;
    private const uint WsGroup = 0x00020000;
    private const uint WsVScroll = 0x00200000;
    private const uint WsBorder = 0x00800000;
    private const uint WsOverlapped = 0x00000000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsExClientEdge = 0x00000200;

    private const uint BsPushButton = 0x00000000;
    private const uint BsDefPushButton = 0x00000001;
    private const uint BsAutoCheckBox = 0x00000003;
    private const uint BsAutoRadioButton = 0x00000009;
    private const uint EsLeft = 0x0000;
    private const uint EsMultiline = 0x0004;
    private const uint EsAutoHScroll = 0x0080;
    private const uint EsAutoVScroll = 0x0040;
    private const uint EsReadOnly = 0x0800;
    private const uint CbsDropDownList = 0x0003;

    private const uint WmDestroy = 0x0002;
    private const uint WmSetFont = 0x0030;
    private const uint WmPaint = 0x000F;
    private const uint WmClose = 0x0010;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmCommand = 0x0111;
    private const uint WmCtlColorEdit = 0x0133;
    private const uint WmCtlColorBtn = 0x0135;
    private const uint WmCtlColorStatic = 0x0138;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmAppCatalogLoaded = 0x8010;
    private const uint WmAppCatalogFailed = 0x8011;
    private const uint WmAppProgress = 0x8012;
    private const uint WmAppInstallFinished = 0x8013;
    private const uint WmAppInstallFailed = 0x8014;

    private const uint BmGetCheck = 0x00F0;
    private const uint BmSetCheck = 0x00F1;
    private const int BstChecked = 1;
    private const uint EmSetSel = 0x00B1;
    private const uint EmScrollCaret = 0x00B7;
    private const uint EmSetLimitText = 0x00C5;
    private const uint EmSetMargins = 0x00D3;
    private const nint EcLeftAndRightMargins = 0x0003;
    private const uint BcmSetShield = 0x160C;
    private const uint CbAddString = 0x0143;
    private const uint CbGetCurSel = 0x0147;
    private const uint CbSetCurSel = 0x014E;
    private const uint CbResetContent = 0x014B;
    private const int CbnSelChange = 1;
    private const int EnChange = 0x0300;
    private const int SwHide = 0;
    private const int SwShow = 5;

    private const uint DtLeft = 0x00000000;
    private const uint DtSingleLine = 0x00000020;
    private const uint DtEndEllipsis = 0x00008000;
    private const int TransparentBkMode = 1;
    private const uint SrcCopy = 0x00CC0020;
    private const uint SpiGetWorkArea = 0x0030;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const uint MbYesNo = 0x00000004;
    private const uint MbIconError = 0x00000010;
    private const uint MbIconWarning = 0x00000030;
    private const uint MbDefButton2 = 0x00000100;
    private const int IdYes = 6;
    private const int TbpfNoProgress = 0;
    private const int TbpfNormal = 2;
    private const int TbpfError = 4;
    private const uint CoinitApartmentThreaded = 2;
    private const uint ClsctxInprocServer = 1;

    private const uint AccentFallbackColorRef = 0x00FF6800;
    private const uint SurfaceColorRef = 0x00FFFFFF;
    private const uint ReaderSurfaceColorRef = 0x00FAFAFA;
    private const uint FooterColorRef = 0x00F6F6F6;
    private const uint DividerColorRef = 0x00E4E4E4;
    private const uint TrackColorRef = 0x00EAEAEA;
    private const uint TextColorRef = 0x001E1E1E;
    private const uint MutedTextColorRef = 0x00626262;
    private const uint SubtleTextColorRef = 0x00848484;

    private static readonly Guid s_clsidTaskbarList = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    private static readonly Guid s_iidTaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");
    private static readonly Lock s_stateLock = new();

    private static SetupInstallerEngine? s_engine;
    private static SetupCommandOptions? s_initialOptions;
    private static int s_currentStep = StepLanguage;
    private static int s_exitCode;
    private static bool s_isInstalling;
    private static bool s_isLoadingCatalog;
    private static nint s_hwnd;
    private static nint s_brandIcon;
    private static nint s_surfaceBrush;
    private static nint s_readerBrush;
    private static nint s_titleFont;
    private static nint s_subtitleFont;
    private static nint s_bodyFont;
    private static uint s_brandAccentColorRef = AccentFallbackColorRef;
    private static unsafe void*** s_taskbarList;

    private static IReadOnlyList<AvailableReleaseOption> s_catalog = [];
    private static string? s_catalogError;
    private static string s_installStatus = string.Empty;
    private static string s_installDetail = string.Empty;
    private static double s_installProgress;
    private static string? s_installError;
    private static string s_installedVersion = string.Empty;
    private static string s_installedDir = string.Empty;
    private static CancellationTokenSource? s_installCts;

    private static nint s_btnBack;
    private static nint s_btnNext;
    private static nint s_btnCancel;

    private static nint s_lblLanguagePrompt;
    private static nint s_radioVi;
    private static nint s_radioEn;

    private static nint s_editTerms;
    private static nint s_checkAcceptTerms;

    private static nint s_lblVersion;
    private static nint s_comboVersion;
    private static nint s_btnRefresh;
    private static nint s_lblInstallScope;
    private static nint s_radioScopeUser;
    private static nint s_radioScopeMachine;
    private static nint s_lblInstallDir;
    private static nint s_editInstallDir;
    private static nint s_btnBrowse;
    private static nint s_lblDiskSpace;
    private static nint s_checkDesktop;
    private static nint s_checkStartMenu;
    private static nint s_checkStartup;

    private static nint s_lblFinishSummary;
    private static nint s_checkLaunchNow;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Wizard entry surfaces setup errors safely.")]
    internal static int Run(SetupInstallerEngine engine, SetupCommandOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(options);

        _ = CoInitializeEx(0, CoinitApartmentThreaded);
        try
        {
            InitializeCommonControls();

            s_engine = engine;
            s_initialOptions = options;
            if (options.Language is { } forcedLanguage)
            {
                SetupStrings.CurrentLanguage = forcedLanguage;
            }

            s_currentStep = options.Mode == SetupMode.ResumePlan ? StepInstalling : StepLanguage;
            s_exitCode = 0;
            s_isInstalling = options.Mode == SetupMode.ResumePlan;
            s_catalog = [];
            s_catalogError = null;
            s_installError = null;
            s_installProgress = options.Mode == SetupMode.ResumePlan ? 0.05 : 0d;
            s_installStatus = options.Mode == SetupMode.ResumePlan ? SetupStrings.CheckingRelease : string.Empty;
            s_installDetail = string.Empty;
            s_installedDir = options.InstallDir;
            s_brandAccentColorRef = Win32ColorParser.ParseColorRef(ClientBrand.ThemeColorHex, AccentFallbackColorRef);
            s_surfaceBrush = CreateSolidBrush(SurfaceColorRef);
            s_readerBrush = CreateSolidBrush(ReaderSurfaceColorRef);

            s_hwnd = CreateWizardWindow();
            if (s_hwnd == 0)
            {
                return 1;
            }

            TryInitializeTaskbarList();
            CreateWizardControls(s_hwnd);
            ApplyLocalizedTexts();
            UpdateStepVisibility();
            if (options.Mode == SetupMode.ResumePlan)
            {
                BeginResumePlan(options);
            }
            else
            {
                BeginLoadCatalog();
            }

            RunMessageLoop();

            s_installCts?.Cancel();
            ReleaseTaskbarList();
            DestroyFonts();
            if (s_surfaceBrush != 0)
            {
                _ = DeleteObject(s_surfaceBrush);
                s_surfaceBrush = 0;
            }

            if (s_readerBrush != 0)
            {
                _ = DeleteObject(s_readerBrush);
                s_readerBrush = 0;
            }

            return s_exitCode;
        }
        finally
        {
            CoUninitialize();
        }
    }

    private static unsafe nint CreateWizardWindow()
    {
        nint hInstance = GetModuleHandleW(null);
        string className = $"NxSetupWindow_{ClientBrand.Slug}";
        string windowTitle = $"{ClientBrand.DisplayName} Setup";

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
                hbrBackground = s_surfaceBrush,
                lpszClassName = pClassName,
            };

            _ = RegisterClassExW(&wc);
        }

        int width = Scale(620, 96);
        int height = Scale(480, 96);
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
                int scaledW = Scale(620, actualDpi);
                int scaledH = Scale(480, actualDpi);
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

    private static void CreateWizardControls(nint hwnd)
    {
        nint hInst = GetModuleHandleW(null);

        s_btnBack = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsPushButton, 0, IdBtnBack);
        s_btnNext = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsDefPushButton, 0, IdBtnNext);
        s_btnCancel = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsPushButton, 0, IdBtnCancel);

        s_lblLanguagePrompt = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1100);
        s_radioVi = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | WsGroup | BsAutoRadioButton, 0, IdRadioVi);
        s_radioEn = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoRadioButton, 0, IdRadioEn);
        _ = SendMessageW(
            SetupStrings.CurrentLanguage == SetupLanguage.Vietnamese ? s_radioVi : s_radioEn,
            BmSetCheck,
            BstChecked,
            0);

        s_editTerms = CreateChild(
            hInst,
            hwnd,
            "EDIT",
            string.Empty,
            WsChild | WsTabStop | WsVScroll | WsBorder | EsLeft | EsMultiline | EsAutoVScroll | EsReadOnly,
            0,
            1201);
        _ = SendMessageW(s_editTerms, EmSetLimitText, 0x7FFFFFFE, 0);
        s_checkAcceptTerms = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoCheckBox, 0, IdCheckAcceptTerms);

        s_lblVersion = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1300);
        s_comboVersion = CreateChild(hInst, hwnd, "COMBOBOX", string.Empty, WsChild | WsTabStop | WsVScroll | CbsDropDownList, 0, IdComboVersion);
        s_btnRefresh = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsPushButton, 0, IdBtnRefresh);
        s_lblInstallScope = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1312);
        s_radioScopeUser = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | WsGroup | BsAutoRadioButton, 0, IdRadioScopeUser);
        s_radioScopeMachine = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoRadioButton, 0, IdRadioScopeMachine);
        bool defaultMachineScope = s_initialOptions is not null
            && (s_initialOptions.MachineScope
                || InstallLayout.IsUnderProgramFiles(s_initialOptions.InstallDir)
                || (!s_initialOptions.InstallDirExplicit && WindowsElevation.IsProcessElevated()));
        _ = SendMessageW(defaultMachineScope ? s_radioScopeMachine : s_radioScopeUser, BmSetCheck, BstChecked, 0);

        s_lblInstallDir = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1305);
        s_editInstallDir = CreateChild(hInst, hwnd, "EDIT", s_initialOptions?.InstallDir ?? string.Empty, WsChild | WsTabStop | EsLeft | EsAutoHScroll, WsExClientEdge, IdEditInstallDir);
        s_btnBrowse = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsPushButton, 0, IdBtnBrowse);
        s_lblDiskSpace = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1309);
        s_checkDesktop = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoCheckBox, 0, IdCheckDesktop);
        s_checkStartMenu = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoCheckBox, 0, IdCheckStartMenu);
        s_checkStartup = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoCheckBox, 0, IdCheckStartup);
        _ = SendMessageW(s_checkDesktop, BmSetCheck, (s_initialOptions?.CreateDesktopShortcut ?? true) ? BstChecked : 0, 0);
        _ = SendMessageW(s_checkStartMenu, BmSetCheck, (s_initialOptions?.CreateStartMenuShortcut ?? true) ? BstChecked : 0, 0);
        _ = SendMessageW(s_checkStartup, BmSetCheck, (s_initialOptions?.RegisterWindowsStartup ?? false) ? BstChecked : 0, 0);

        s_lblFinishSummary = CreateChild(hInst, hwnd, "STATIC", string.Empty, WsChild, 0, 1501);
        s_checkLaunchNow = CreateChild(hInst, hwnd, "BUTTON", string.Empty, WsChild | WsTabStop | BsAutoCheckBox, 0, IdCheckLaunchNow);
        _ = SendMessageW(s_checkLaunchNow, BmSetCheck, BstChecked, 0);

        LayoutControls(hwnd);
    }

    private static unsafe void LayoutControls(nint hwnd)
    {
        RECT client;
        _ = GetClientRect(hwnd, &client);
        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = 96;
        }

        DestroyFonts();
        s_titleFont = CreateFontW(-Scale(17, dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        s_subtitleFont = CreateFontW(-Scale(12, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        s_bodyFont = CreateFontW(-Scale(13, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        ApplyFont(s_bodyFont, s_btnBack, s_btnNext, s_btnCancel, s_lblLanguagePrompt, s_radioVi, s_radioEn,
            s_editTerms, s_checkAcceptTerms, s_lblVersion, s_comboVersion, s_btnRefresh, s_lblInstallScope,
            s_radioScopeUser, s_radioScopeMachine, s_lblInstallDir, s_editInstallDir, s_btnBrowse, s_lblDiskSpace,
            s_checkDesktop, s_checkStartMenu, s_checkStartup, s_lblFinishSummary, s_checkLaunchNow);

        int pad = Scale(24, dpi);
        int cw = client.right - client.left;
        int ch = client.bottom - client.top;
        int contentW = cw - (pad * 2);
        int footerY = ch - Scale(42, dpi);
        int btnW = Scale(96, dpi);
        int btnH = Scale(30, dpi);
        int gap = Scale(8, dpi);

        Move(s_btnCancel, cw - pad - btnW, footerY, btnW, btnH);
        Move(s_btnNext, cw - pad - (btnW * 2) - gap, footerY, btnW, btnH);
        Move(s_btnBack, cw - pad - (btnW * 3) - (gap * 2), footerY, btnW, btnH);

        int y0 = Scale(88, dpi);
        Move(s_lblLanguagePrompt, pad, y0, contentW, Scale(22, dpi));
        Move(s_radioVi, pad + Scale(4, dpi), y0 + Scale(32, dpi), contentW - Scale(8, dpi), Scale(24, dpi));
        Move(s_radioEn, pad + Scale(4, dpi), y0 + Scale(64, dpi), contentW - Scale(8, dpi), Scale(24, dpi));

        int footerTop = ch - Scale(56, dpi);
        int termsHeight = Math.Max(Scale(210, dpi), footerTop - y0 - Scale(46, dpi));
        int editMargin = Scale(10, dpi);
        nint packedMargins = (editMargin << 16) | (editMargin & 0xFFFF);
        _ = SendMessageW(s_editTerms, EmSetMargins, EcLeftAndRightMargins, packedMargins);
        Move(s_editTerms, pad, y0, contentW, termsHeight);
        Move(s_checkAcceptTerms, pad, y0 + termsHeight + Scale(10, dpi), contentW, Scale(26, dpi));

        int smallBtnW = Scale(86, dpi);
        int optY = Scale(82, dpi);
        Move(s_lblVersion, pad, optY, contentW, Scale(18, dpi));
        Move(s_comboVersion, pad, optY + Scale(21, dpi), contentW - smallBtnW - gap, Scale(200, dpi));
        Move(s_btnRefresh, cw - pad - smallBtnW, optY + Scale(21, dpi), smallBtnW, Scale(26, dpi));

        Move(s_lblInstallScope, pad, optY + Scale(56, dpi), contentW, Scale(18, dpi));
        Move(s_radioScopeUser, pad + Scale(4, dpi), optY + Scale(77, dpi), contentW - Scale(8, dpi), Scale(22, dpi));
        Move(s_radioScopeMachine, pad + Scale(4, dpi), optY + Scale(101, dpi), contentW - Scale(8, dpi), Scale(22, dpi));

        Move(s_lblInstallDir, pad, optY + Scale(132, dpi), contentW, Scale(18, dpi));
        Move(s_editInstallDir, pad, optY + Scale(153, dpi), contentW - smallBtnW - gap, Scale(26, dpi));
        Move(s_btnBrowse, cw - pad - smallBtnW, optY + Scale(153, dpi), smallBtnW, Scale(26, dpi));
        Move(s_lblDiskSpace, pad, optY + Scale(183, dpi), contentW, Scale(18, dpi));

        Move(s_checkDesktop, pad, optY + Scale(208, dpi), contentW, Scale(22, dpi));
        Move(s_checkStartMenu, pad, optY + Scale(232, dpi), contentW, Scale(22, dpi));
        Move(s_checkStartup, pad, optY + Scale(256, dpi), contentW, Scale(22, dpi));

        Move(s_lblFinishSummary, pad, y0 + Scale(8, dpi), contentW, Scale(56, dpi));
        Move(s_checkLaunchNow, pad, y0 + Scale(76, dpi), contentW, Scale(26, dpi));
    }

    private static void ApplyLocalizedTexts()
    {
        _ = SetWindowTextW(s_hwnd, $"{ClientBrand.DisplayName} Setup");
        _ = SetWindowTextW(s_btnBack, SetupStrings.BackButton);
        _ = SetWindowTextW(s_btnCancel, SetupStrings.CancelButton);

        _ = SetWindowTextW(s_lblLanguagePrompt, SetupStrings.LanguagePrompt);
        _ = SetWindowTextW(s_radioVi, SetupStrings.LanguageVietnameseOption);
        _ = SetWindowTextW(s_radioEn, SetupStrings.LanguageEnglishOption);

        _ = SetWindowTextW(
            s_editTerms,
            SetupStrings.GetTermsAndPrivacyText(
                ClientBrand.DisplayName,
                ClientBrand.StorageCompany,
                SetupStrings.CurrentLanguage,
                ClientBrand.StorageProduct));
        _ = SendMessageW(s_editTerms, EmSetSel, 0, 0);
        _ = SendMessageW(s_editTerms, EmScrollCaret, 0, 0);
        _ = SetWindowTextW(s_checkAcceptTerms, SetupStrings.AcceptTermsCheckbox);

        _ = SetWindowTextW(s_lblVersion, SetupStrings.VersionLabel);
        _ = SetWindowTextW(s_btnRefresh, SetupStrings.RefreshButton);
        _ = SetWindowTextW(s_lblInstallScope, SetupStrings.InstallScopeLabel);
        _ = SetWindowTextW(s_radioScopeUser, SetupStrings.InstallScopeCurrentUser);
        _ = SetWindowTextW(s_radioScopeMachine, SetupStrings.InstallScopeAllUsers);
        _ = SetWindowTextW(s_lblInstallDir, SetupStrings.InstallDirLabel);
        _ = SetWindowTextW(s_btnBrowse, SetupStrings.BrowseButton);
        _ = SetWindowTextW(s_checkDesktop, SetupStrings.DesktopShortcutCheckbox);
        _ = SetWindowTextW(s_checkStartMenu, SetupStrings.StartMenuShortcutCheckbox);
        _ = SetWindowTextW(s_checkStartup, SetupStrings.WindowsStartupCheckbox);

        _ = SetWindowTextW(s_checkLaunchNow, SetupStrings.LaunchNowCheckbox(ClientBrand.DisplayName));
        PopulateCatalogCombo();
        UpdateDiskSpaceLabel();
        UpdateStepButtons();
        InvalidateWindow();
    }

    private static void UpdateStepVisibility()
    {
        bool s1 = s_currentStep == StepLanguage;
        bool s2 = s_currentStep == StepTerms;
        bool s3 = s_currentStep == StepOptions;
        bool s5 = s_currentStep == StepFinish;

        SetVisible(s1, s_lblLanguagePrompt, s_radioVi, s_radioEn);
        SetVisible(s2, s_editTerms, s_checkAcceptTerms);
        SetVisible(s3, s_lblVersion, s_comboVersion, s_btnRefresh, s_lblInstallScope, s_radioScopeUser, s_radioScopeMachine, s_lblInstallDir, s_editInstallDir, s_btnBrowse, s_lblDiskSpace, s_checkDesktop, s_checkStartMenu, s_checkStartup);
        SetVisible(s5, s_lblFinishSummary, s_checkLaunchNow);

        if (s2)
        {
            _ = SendMessageW(s_editTerms, EmSetSel, 0, 0);
            _ = SendMessageW(s_editTerms, EmScrollCaret, 0, 0);
        }

        if (s5)
        {
            _ = SetWindowTextW(s_lblFinishSummary, SetupStrings.Step5Summary(ClientBrand.DisplayName, s_installedVersion, s_installedDir));
        }

        UpdateStepButtons();
        InvalidateWindow();
    }

    private static void UpdateStepButtons()
    {
        SetVisible(s_currentStep is StepTerms or StepOptions, s_btnBack);
        SetVisible(s_currentStep != StepInstalling, s_btnNext);
        SetVisible(s_currentStep != StepFinish, s_btnCancel);

        string nextText = s_currentStep switch
        {
            StepOptions => SetupStrings.InstallButton,
            StepFinish => SetupStrings.FinishButton,
            _ => SetupStrings.NextButton,
        };
        _ = SetWindowTextW(s_btnNext, nextText);

        bool nextEnabled = s_currentStep switch
        {
            StepLanguage => true,
            StepTerms => SendMessageW(s_checkAcceptTerms, BmGetCheck, 0, 0) == BstChecked,
            StepOptions => !s_isLoadingCatalog && s_catalog.Count > 0,
            StepFinish => true,
            _ => false,
        };

        _ = EnableWindow(s_btnNext, nextEnabled ? 1 : 0);
        _ = EnableWindow(s_btnBack, s_currentStep is StepTerms or StepOptions ? 1 : 0);
        _ = EnableWindow(s_btnRefresh, s_isLoadingCatalog ? 0 : 1);
        bool showShield = s_currentStep == StepOptions && NeedsElevationForCurrentSelection();
        _ = SendMessageW(s_btnNext, BcmSetShield, 0, showShield ? 1 : 0);
    }

    private static bool IsMachineScopeSelected() =>
        SendMessageW(s_radioScopeMachine, BmGetCheck, 0, 0) == BstChecked;

    private static bool NeedsElevationForCurrentSelection()
    {
        if (WindowsElevation.IsProcessElevated())
        {
            return false;
        }

        string dir = ReadWindowText(s_editInstallDir);
        return IsMachineScopeSelected() || WindowsElevation.RequiresElevation(dir);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Catalog load failures are reported cleanly in the wizard UI.")]
    private static void BeginLoadCatalog()
    {
        if (s_engine is null || s_isLoadingCatalog)
        {
            return;
        }

        s_isLoadingCatalog = true;
        s_catalogError = null;
        _ = SendMessageW(s_comboVersion, CbResetContent, 0, 0);
        _ = SendComboString(s_comboVersion, SetupStrings.LoadingVersions);
        _ = SendMessageW(s_comboVersion, CbSetCurSel, 0, 0);
        UpdateStepButtons();

        SetupInstallerEngine engine = s_engine;
        _ = Task.Run(async () =>
        {
            try
            {
                IReadOnlyList<AvailableReleaseOption> list = await engine
                    .ListAvailableReleasesAsync(CancellationToken.None)
                    .ConfigureAwait(false);
                lock (s_stateLock)
                {
                    s_catalog = list;
                    s_catalogError = null;
                }

                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppCatalogLoaded, 0, 0);
                }
            }
            catch (Exception ex)
            {
                lock (s_stateLock)
                {
                    s_catalog = [];
                    s_catalogError = SetupStrings.FormatError(ex, ClientBrand.DisplayName);
                }

                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppCatalogFailed, 0, 0);
                }
            }
        }, CancellationToken.None);
    }

    private static void PopulateCatalogCombo()
    {
        if (s_isLoadingCatalog)
        {
            return;
        }

        IReadOnlyList<AvailableReleaseOption> items;
        lock (s_stateLock)
        {
            items = s_catalog;
        }

        int prevIndex = (int)SendMessageW(s_comboVersion, CbGetCurSel, 0, 0);
        _ = SendMessageW(s_comboVersion, CbResetContent, 0, 0);
        if (items.Count == 0)
        {
            _ = SendComboString(s_comboVersion, s_catalogError ?? SetupStrings.FormatError(new BrandPackageNotFoundException("empty"), ClientBrand.DisplayName));
            _ = SendMessageW(s_comboVersion, CbSetCurSel, 0, 0);
            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            _ = SendComboString(s_comboVersion, items[i].FormatLabel(SetupStrings.CurrentLanguage, isRecommended: i == 0));
        }

        int targetIndex = prevIndex >= 0 && prevIndex < items.Count ? prevIndex : 0;
        _ = SendMessageW(s_comboVersion, CbSetCurSel, targetIndex, 0);
    }

    private static void UpdateDiskSpaceLabel()
    {
        IReadOnlyList<AvailableReleaseOption> items;
        lock (s_stateLock)
        {
            items = s_catalog;
        }

        if (items.Count == 0)
        {
            _ = SetWindowTextW(s_lblDiskSpace, s_catalogError ?? string.Empty);
            return;
        }

        int idx = (int)SendMessageW(s_comboVersion, CbGetCurSel, 0, 0);
        if (idx < 0 || idx >= items.Count)
        {
            idx = 0;
        }

        double reqMb = items[idx].Artifact.SizeBytes / (1024d * 1024d);
        string currentDir = ReadWindowText(s_editInstallDir);
        double freeMb = WindowsFolderBrowser.TryGetFreeDiskBytes(currentDir, out ulong freeBytes)
            ? freeBytes / (1024d * 1024d)
            : 0d;

        _ = SetWindowTextW(s_lblDiskSpace, SetupStrings.DiskSpaceSummary(reqMb, freeMb));
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Installation errors return the user cleanly to Step 3.")]
    private static void StartInstallation()
    {
        if (s_engine is null || s_isInstalling)
        {
            return;
        }

        IReadOnlyList<AvailableReleaseOption> items;
        lock (s_stateLock)
        {
            items = s_catalog;
        }

        if (items.Count == 0)
        {
            return;
        }

        int idx = (int)SendMessageW(s_comboVersion, CbGetCurSel, 0, 0);
        if (idx < 0 || idx >= items.Count)
        {
            idx = 0;
        }

        string rawDir = ReadWindowText(s_editInstallDir);
        string userDataDir = InstallLayout.GetUserDataDirectory(ClientBrand.StorageCompany, ClientBrand.StorageProduct);
        if (!SetupInstallPlan.TryValidateInstallDirectory(rawDir, userDataDir, SetupStrings.CurrentLanguage, out string validDir, out string validationError))
        {
            _ = MessageBoxW(s_hwnd, validationError, $"{ClientBrand.DisplayName} Setup", MbIconWarning);
            return;
        }

        AvailableReleaseOption selected = items[idx];
        bool machineScope = IsMachineScopeSelected() || InstallLayout.IsUnderProgramFiles(validDir);
        SetupInstallPlan plan = new(
            validDir,
            selected,
            CreateDesktopShortcut: SendMessageW(s_checkDesktop, BmGetCheck, 0, 0) == BstChecked,
            CreateStartMenuShortcut: SendMessageW(s_checkStartMenu, BmGetCheck, 0, 0) == BstChecked,
            RegisterWindowsStartup: SendMessageW(s_checkStartup, BmGetCheck, 0, 0) == BstChecked,
            MachineScope: machineScope);

        if (!WindowsElevation.IsProcessElevated() && (machineScope || WindowsElevation.RequiresElevation(validDir)))
        {
            string resumeArgs = WindowsElevation.BuildResumePlanArguments(plan, SetupStrings.CurrentLanguage);
            if (WindowsElevation.TryStartElevated(resumeArgs, out bool cancelledByUser))
            {
                s_exitCode = 0;
                _ = DestroyWindow(s_hwnd);
                return;
            }

            if (!cancelledByUser)
            {
                _ = MessageBoxW(
                    s_hwnd,
                    SetupStrings.CurrentLanguage == SetupLanguage.Vietnamese
                        ? "Không thể khởi chạy trình cài đặt với quyền Quản trị viên."
                        : "Unable to launch the installer with Administrator privileges.",
                    $"{ClientBrand.DisplayName} Setup",
                    MbIconWarning);
            }

            return;
        }

        BeginExecutePlan(plan);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Elevated resume failures return the user cleanly to Step 3.")]
    private static void BeginResumePlan(SetupCommandOptions options)
    {
        if (s_engine is null)
        {
            return;
        }

        s_installCts?.Dispose();
        s_installCts = new CancellationTokenSource();
        CancellationToken ct = s_installCts.Token;
        SetupInstallerEngine engine = s_engine;

        Progress<SetupProgressReport> progress = CreateInstallProgressReporter();

        _ = Task.Run(async () =>
        {
            try
            {
                IReadOnlyList<AvailableReleaseOption> available = await engine
                    .ListAvailableReleasesAsync(ct)
                    .ConfigureAwait(false);
                lock (s_stateLock)
                {
                    s_catalog = available;
                    s_catalogError = null;
                }

                AvailableReleaseOption selected = available[0];
                if (!string.IsNullOrWhiteSpace(options.TargetVersion))
                {
                    string target = options.TargetVersion.Trim().TrimStart('v', 'V');
                    foreach (AvailableReleaseOption candidate in available)
                    {
                        if (string.Equals(candidate.Version, target, StringComparison.OrdinalIgnoreCase))
                        {
                            selected = candidate;
                            break;
                        }
                    }
                }

                SetupInstallPlan plan = new(
                    options.InstallDir,
                    selected,
                    options.CreateDesktopShortcut,
                    options.CreateStartMenuShortcut,
                    options.RegisterWindowsStartup,
                    options.MachineScope || InstallLayout.IsUnderProgramFiles(options.InstallDir));
                s_installedDir = plan.InstallDir;
                s_installedVersion = selected.Version;

                _ = await engine.ExecuteInstallPlanAsync(plan, launchAfter: false, progress, ct).ConfigureAwait(false);
                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppInstallFinished, 0, 0);
                }
            }
            catch (OperationCanceledException)
            {
                s_exitCode = 1;
            }
            catch (Exception ex)
            {
                lock (s_stateLock)
                {
                    s_installError = SetupStrings.FormatError(ex, ClientBrand.DisplayName);
                }

                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppInstallFailed, 0, 0);
                }
            }
        }, CancellationToken.None);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Installation errors return the user cleanly to Step 3.")]
    private static void BeginExecutePlan(SetupInstallPlan plan)
    {
        if (s_engine is null)
        {
            return;
        }

        s_isInstalling = true;
        s_installedDir = plan.InstallDir;
        s_installedVersion = plan.SelectedRelease.Version;
        s_installError = null;
        s_installProgress = 0.05;
        s_installStatus = SetupStrings.Preparing;
        s_installDetail = string.Empty;
        s_currentStep = StepInstalling;
        UpdateStepVisibility();

        s_installCts?.Dispose();
        s_installCts = new CancellationTokenSource();
        CancellationToken ct = s_installCts.Token;
        SetupInstallerEngine engine = s_engine;
        Progress<SetupProgressReport> progress = CreateInstallProgressReporter();

        _ = Task.Run(async () =>
        {
            try
            {
                _ = await engine.ExecuteInstallPlanAsync(plan, launchAfter: false, progress, ct).ConfigureAwait(false);
                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppInstallFinished, 0, 0);
                }
            }
            catch (OperationCanceledException)
            {
                s_exitCode = 1;
            }
            catch (Exception ex)
            {
                lock (s_stateLock)
                {
                    s_installError = SetupStrings.FormatError(ex, ClientBrand.DisplayName);
                }

                if (s_hwnd != 0)
                {
                    _ = PostMessageW(s_hwnd, WmAppInstallFailed, 0, 0);
                }
            }
        }, CancellationToken.None);
    }

    private static Progress<SetupProgressReport> CreateInstallProgressReporter() =>
        new(static report =>
        {
            lock (s_stateLock)
            {
                s_installStatus = report.StatusText;
                s_installDetail = report.DetailText;
                s_installProgress = Math.Clamp(report.Progress, 0d, 1d);
            }

            if (s_hwnd != 0)
            {
                _ = PostMessageW(s_hwnd, WmAppProgress, 0, 0);
            }
        });

    private static void RunMessageLoop()
    {
        unsafe
        {
            MSG msg;
            while (GetMessageW(&msg, 0, 0, 0) > 0)
            {
                if (IsDialogMessageW(s_hwnd, &msg) == 0)
                {
                    _ = TranslateMessage(&msg);
                    _ = DispatchMessageW(&msg);
                }
            }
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
            case WmCtlColorBtn:
            case WmCtlColorEdit:
                if (lParam == s_editTerms && s_readerBrush != 0)
                {
                    _ = SetBkColor(wParam, ReaderSurfaceColorRef);
                    _ = SetTextColor(wParam, TextColorRef);
                    return s_readerBrush;
                }

                _ = SetBkColor(wParam, SurfaceColorRef);
                _ = SetTextColor(wParam, TextColorRef);
                return s_surfaceBrush;

            case WmDpiChanged:
                if (lParam != 0)
                {
                    RECT* suggested = (RECT*)lParam;
                    _ = SetWindowPos(hwnd, 0, suggested->left, suggested->top, suggested->right - suggested->left, suggested->bottom - suggested->top, 0x0004 | 0x0014);
                    LayoutControls(hwnd);
                    InvalidateWindow();
                }
                return 0;

            case WmAppCatalogLoaded:
                s_isLoadingCatalog = false;
                PopulateCatalogCombo();
                UpdateDiskSpaceLabel();
                UpdateStepButtons();
                return 0;

            case WmAppCatalogFailed:
                s_isLoadingCatalog = false;
                PopulateCatalogCombo();
                UpdateDiskSpaceLabel();
                UpdateStepButtons();
                if (s_currentStep == StepOptions && !string.IsNullOrEmpty(s_catalogError))
                {
                    _ = MessageBoxW(hwnd, s_catalogError, $"{ClientBrand.DisplayName} Setup", MbIconWarning);
                }
                return 0;

            case WmAppProgress:
                UpdateTaskbarProgress(hwnd);
                InvalidateWindow();
                return 0;

            case WmAppInstallFinished:
                s_isInstalling = false;
                SetTaskbarState(hwnd, TbpfNoProgress);
                s_currentStep = StepFinish;
                UpdateStepVisibility();
                return 0;

            case WmAppInstallFailed:
                s_isInstalling = false;
                SetTaskbarState(hwnd, TbpfError);
                string? err;
                lock (s_stateLock)
                {
                    err = s_installError;
                }

                if (!string.IsNullOrEmpty(err))
                {
                    _ = MessageBoxW(hwnd, err, $"{ClientBrand.DisplayName} Setup", MbIconError);
                }

                SetTaskbarState(hwnd, TbpfNoProgress);
                s_currentStep = StepOptions;
                UpdateStepVisibility();
                return 0;

            case WmCommand:
                HandleCommand(hwnd, wParam);
                return 0;

            case WmClose:
                if (s_isInstalling)
                {
                    int choice = MessageBoxW(hwnd, SetupStrings.CancelConfirmMessage, $"{ClientBrand.DisplayName} Setup", MbYesNo | MbIconWarning | MbDefButton2);
                    if (choice != IdYes)
                    {
                        return 0;
                    }

                    s_exitCode = 1;
                    s_installCts?.Cancel();
                }

                _ = DestroyWindow(hwnd);
                return 0;

            case WmPaint:
                PaintWizard(hwnd);
                return 0;

            case WmDestroy:
                s_hwnd = 0;
                PostQuitMessage(0);
                return 0;

            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static void HandleCommand(nint hwnd, nint wParam)
    {
        int id = (int)(wParam & 0xFFFF);
        int notify = (int)((wParam >> 16) & 0xFFFF);

        switch (id)
        {
            case IdRadioVi:
                SetupStrings.CurrentLanguage = SetupLanguage.Vietnamese;
                ApplyLocalizedTexts();
                break;

            case IdRadioEn:
                SetupStrings.CurrentLanguage = SetupLanguage.English;
                ApplyLocalizedTexts();
                break;

            case IdCheckAcceptTerms:
                UpdateStepButtons();
                break;

            case IdComboVersion when notify == CbnSelChange:
                UpdateDiskSpaceLabel();
                break;

            case IdEditInstallDir when notify == EnChange:
                UpdateDiskSpaceLabel();
                UpdateStepButtons();
                break;

            case IdRadioScopeUser:
                _ = SetWindowTextW(s_editInstallDir, InstallLayout.GetDefaultInstallDirectory(ClientBrand.AssemblyName));
                UpdateDiskSpaceLabel();
                UpdateStepButtons();
                break;

            case IdRadioScopeMachine:
                _ = SetWindowTextW(s_editInstallDir, InstallLayout.GetMachineInstallDirectory(ClientBrand.AssemblyName));
                UpdateDiskSpaceLabel();
                UpdateStepButtons();
                break;

            case IdBtnRefresh:
                BeginLoadCatalog();
                break;

            case IdBtnBrowse:
                string currentDir = ReadWindowText(s_editInstallDir);
                string? chosen = WindowsFolderBrowser.BrowseForFolder(hwnd, SetupStrings.InstallDirLabel, currentDir);
                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    _ = SetWindowTextW(s_editInstallDir, chosen);
                    bool underProgramFiles = InstallLayout.IsUnderProgramFiles(chosen);
                    _ = SendMessageW(s_radioScopeMachine, BmSetCheck, underProgramFiles ? BstChecked : 0, 0);
                    _ = SendMessageW(s_radioScopeUser, BmSetCheck, underProgramFiles ? 0 : BstChecked, 0);
                    UpdateDiskSpaceLabel();
                    UpdateStepButtons();
                }
                break;

            case IdBtnBack:
                if (s_currentStep > StepLanguage && !s_isInstalling)
                {
                    s_currentStep--;
                    UpdateStepVisibility();
                }
                break;

            case IdBtnNext:
                if (s_currentStep == StepLanguage)
                {
                    s_currentStep = StepTerms;
                    UpdateStepVisibility();
                }
                else if (s_currentStep == StepTerms)
                {
                    s_currentStep = StepOptions;
                    UpdateStepVisibility();
                }
                else if (s_currentStep == StepOptions)
                {
                    StartInstallation();
                }
                else if (s_currentStep == StepFinish)
                {
                    if (SendMessageW(s_checkLaunchNow, BmGetCheck, 0, 0) == BstChecked)
                    {
                        SetupInstallerEngine.LaunchBrandExecutable(s_installedDir);
                    }

                    _ = DestroyWindow(hwnd);
                }
                break;

            case IdBtnCancel:
                _ = PostMessageW(hwnd, WmClose, 0, 0);
                break;

            default:
                break;
        }
    }

    private static unsafe void InitializeCommonControls()
    {
        INITCOMMONCONTROLSEX icc = new() { dwSize = (uint)sizeof(INITCOMMONCONTROLSEX), dwICC = 0x00004000 };
        _ = InitCommonControlsEx(&icc);
    }

    private static unsafe void PaintWizard(nint hwnd)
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

        int pad = Scale(24, dpi);
        int headerBottom = Scale(72, dpi);
        int footerTop = height - Scale(56, dpi);

        RECT footerRect = new() { left = 0, top = footerTop, right = width, bottom = height };
        nint footerBrush = CreateSolidBrush(FooterColorRef);
        _ = FillRect(memDc, &footerRect, footerBrush);
        _ = DeleteObject(footerBrush);

        nint divBrush = CreateSolidBrush(DividerColorRef);
        RECT topDiv = new() { left = 0, top = headerBottom, right = width, bottom = headerBottom + 1 };
        RECT botDiv = new() { left = 0, top = footerTop, right = width, bottom = footerTop + 1 };
        _ = FillRect(memDc, &topDiv, divBrush);
        _ = FillRect(memDc, &botDiv, divBrush);
        _ = DeleteObject(divBrush);

        int iconSize = Scale(34, dpi);
        int textLeft = s_brandIcon != 0 ? pad + iconSize + Scale(12, dpi) : pad;
        if (s_brandIcon != 0)
        {
            _ = DrawIconEx(memDc, pad, Scale(19, dpi), s_brandIcon, iconSize, iconSize, 0, 0, 3);
        }

        (string title, string subtitle) = s_currentStep switch
        {
            StepLanguage => (SetupStrings.Step1Title, SetupStrings.Step1Subtitle),
            StepTerms => (SetupStrings.Step2Title, SetupStrings.Step2Subtitle),
            StepOptions => (SetupStrings.Step3Title, SetupStrings.Step3Subtitle),
            StepInstalling => (SetupStrings.Step4Title, SetupStrings.Step4Subtitle),
            _ => (SetupStrings.Step5Title, SetupStrings.Step5Subtitle),
        };

        _ = SetBkMode(memDc, TransparentBkMode);
        nint oldFont = SelectObject(memDc, s_titleFont);
        _ = SetTextColor(memDc, TextColorRef);
        RECT titleRect = new() { left = textLeft, top = Scale(16, dpi), right = width - pad, bottom = Scale(40, dpi) };
        _ = DrawTextW(memDc, title, -1, &titleRect, DtLeft | DtSingleLine | DtEndEllipsis);

        _ = SelectObject(memDc, s_subtitleFont);
        _ = SetTextColor(memDc, MutedTextColorRef);
        RECT subRect = new() { left = textLeft, top = Scale(41, dpi), right = width - pad, bottom = Scale(62, dpi) };
        _ = DrawTextW(memDc, subtitle, -1, &subRect, DtLeft | DtSingleLine | DtEndEllipsis);

        if (s_currentStep == StepInstalling)
        {
            string status;
            string detail;
            double progress;
            lock (s_stateLock)
            {
                status = s_installStatus;
                detail = s_installDetail;
                progress = s_installProgress;
            }

            _ = SelectObject(memDc, s_bodyFont);
            _ = SetTextColor(memDc, TextColorRef);
            RECT statusRect = new() { left = pad, top = Scale(116, dpi), right = width - pad, bottom = Scale(142, dpi) };
            _ = DrawTextW(memDc, status, -1, &statusRect, DtLeft | DtSingleLine | DtEndEllipsis);

            if (!string.IsNullOrEmpty(detail))
            {
                _ = SelectObject(memDc, s_subtitleFont);
                _ = SetTextColor(memDc, SubtleTextColorRef);
                RECT detailRect = new() { left = pad, top = Scale(146, dpi), right = width - pad, bottom = Scale(168, dpi) };
                _ = DrawTextW(memDc, detail, -1, &detailRect, DtLeft | DtSingleLine | DtEndEllipsis);
            }

            int barTop = Scale(182, dpi);
            int barBottom = Scale(196, dpi);
            int barRadius = Scale(7, dpi);
            nint trackPen = CreatePen(0, 1, TrackColorRef);
            nint trackBrush = CreateSolidBrush(TrackColorRef);
            nint oldPen = SelectObject(memDc, trackPen);
            nint oldBrush = SelectObject(memDc, trackBrush);
            _ = RoundRect(memDc, pad, barTop, width - pad, barBottom, barRadius, barRadius);

            int fillWidth = (int)Math.Round((width - pad - pad) * Math.Clamp(progress, 0d, 1d));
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
        }

        _ = SelectObject(memDc, oldFont);
        _ = BitBlt(hdc, 0, 0, width, height, memDc, 0, 0, SrcCopy);
        _ = SelectObject(memDc, oldBmp);
        _ = DeleteObject(memBmp);
        _ = DeleteDC(memDc);
        _ = EndPaint(hwnd, &ps);
    }

    private static nint CreateChild(nint hInst, nint parent, string className, string text, uint style, uint exStyle, int id) =>
        CreateWindowExW(exStyle, className, text, style, 0, 0, 10, 10, parent, id, hInst, 0);

    private static void Move(nint hwnd, int x, int y, int w, int h) =>
        _ = MoveWindow(hwnd, x, y, w, h, bRepaint: 1);

    private static void SetVisible(bool visible, params nint[] hwnds)
    {
        int cmd = visible ? SwShow : SwHide;
        foreach (nint hwnd in hwnds)
        {
            if (hwnd != 0)
            {
                _ = ShowWindow(hwnd, cmd);
            }
        }
    }

    private static void ApplyFont(nint font, params nint[] hwnds)
    {
        foreach (nint hwnd in hwnds)
        {
            if (hwnd != 0)
            {
                _ = SendMessageW(hwnd, WmSetFont, font, 1);
            }
        }
    }

    private static unsafe nint SendComboString(nint comboHwnd, string text)
    {
        fixed (char* pText = text)
        {
            return SendMessageW(comboHwnd, CbAddString, 0, (nint)pText);
        }
    }

    private static unsafe string ReadWindowText(nint hwnd)
    {
        int len = GetWindowTextLengthW(hwnd);
        if (len <= 0)
        {
            return string.Empty;
        }

        char[] buffer = new char[len + 1];
        fixed (char* pBuf = buffer)
        {
            int copied = GetWindowTextW(hwnd, pBuf, buffer.Length);
            return new string(pBuf, 0, Math.Max(0, copied));
        }
    }

    private static unsafe void InvalidateWindow()
    {
        if (s_hwnd != 0)
        {
            _ = InvalidateRect(s_hwnd, null, bErase: 0);
        }
    }

    private static void DestroyFonts()
    {
        if (s_titleFont != 0) { _ = DeleteObject(s_titleFont); s_titleFont = 0; }
        if (s_subtitleFont != 0) { _ = DeleteObject(s_subtitleFont); s_subtitleFont = 0; }
        if (s_bodyFont != 0) { _ = DeleteObject(s_bodyFont); s_bodyFont = 0; }
    }

    private static unsafe void TryInitializeTaskbarList()
    {
        Guid clsid = s_clsidTaskbarList;
        Guid iid = s_iidTaskbarList3;
        if (CoCreateInstance(in clsid, 0, ClsctxInprocServer, in iid, out nint ptr) == 0 && ptr != 0)
        {
            s_taskbarList = (void***)ptr;
            delegate* unmanaged[Stdcall]<void*, int> hrInit =
                (delegate* unmanaged[Stdcall]<void*, int>)(*s_taskbarList)[3];
            _ = hrInit(s_taskbarList);
        }
    }

    private static unsafe void UpdateTaskbarProgress(nint hwnd)
    {
        if (s_taskbarList == null)
        {
            return;
        }

        double progress;
        lock (s_stateLock)
        {
            progress = s_installProgress;
        }

        SetTaskbarState(hwnd, TbpfNormal);
        delegate* unmanaged[Stdcall]<void*, nint, ulong, ulong, int> setProgressValue =
            (delegate* unmanaged[Stdcall]<void*, nint, ulong, ulong, int>)(*s_taskbarList)[9];
        _ = setProgressValue(s_taskbarList, hwnd, (ulong)Math.Round(progress * 1000d), 1000UL);
    }

    private static unsafe void SetTaskbarState(nint hwnd, int flags)
    {
        if (s_taskbarList == null)
        {
            return;
        }

        delegate* unmanaged[Stdcall]<void*, nint, int, int> setProgressState =
            (delegate* unmanaged[Stdcall]<void*, nint, int, int>)(*s_taskbarList)[10];
        _ = setProgressState(s_taskbarList, hwnd, flags);
    }

    private static unsafe void ReleaseTaskbarList()
    {
        if (s_taskbarList != null)
        {
            delegate* unmanaged[Stdcall]<void*, uint> release =
                (delegate* unmanaged[Stdcall]<void*, uint>)(*s_taskbarList)[2];
            _ = release(s_taskbarList);
            s_taskbarList = null;
        }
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

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);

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
    private static partial int SetWindowTextW(nint hWnd, string lpString);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint hWnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint hWnd, char* lpString, int nMaxCount);

    [LibraryImport("user32.dll")]
    private static partial int MoveWindow(nint hWnd, int x, int y, int nWidth, int nHeight, int bRepaint);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    private static partial int EnableWindow(nint hWnd, int bEnable);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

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
    private static unsafe partial int IsDialogMessageW(nint hDlg, MSG* lpMsg);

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
    private static partial uint SetBkColor(nint hdc, uint color);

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
