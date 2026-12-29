// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nx.Install.Presentation;

/// <summary>The Win32 constants, structures and imports of the installer's windows.</summary>
[SupportedOSPlatform("windows")]
internal static partial class Win32
{
    internal const uint WsOverlapped = 0x00000000;
    internal const uint WsCaption = 0x00C00000;
    internal const uint WsSysMenu = 0x00080000;
    internal const uint WsMinimizeBox = 0x00020000;
    internal const uint WsVisible = 0x10000000;
    internal const uint WmDestroy = 0x0002;
    internal const uint WmPaint = 0x000F;
    internal const uint WmClose = 0x0010;
    internal const uint WmEraseBkgnd = 0x0014;
    internal const uint WmSettingChange = 0x001A;
    internal const uint WmKeyDown = 0x0100;
    internal const uint WmLButtonUp = 0x0202;
    internal const uint WmDpiChanged = 0x02E0;
    internal const uint WmApp = 0x8000;
    internal const uint DtLeft = 0x00000000;
    internal const uint DtCenter = 0x00000001;
    internal const uint DtVCenter = 0x00000004;
    internal const uint DtWordBreak = 0x00000010;
    internal const uint DtSingleLine = 0x00000020;
    internal const uint DtNoPrefix = 0x00000800;
    internal const uint DtCalcRect = 0x00000400;
    internal const uint MbIconError = 0x00000010;
    internal const uint DtEndEllipsis = 0x00008000;
    internal const int TransparentBkMode = 1;
    internal const uint SrcCopy = 0x00CC0020;
    internal const uint SpiGetWorkArea = 0x0030;
    internal const int DwmwaUseImmersiveDarkMode = 20;
    internal const int DwmwaWindowCornerPreference = 33;
    internal const int DwmwcpRound = 2;
    internal const int SwRestore = 9;
    internal const uint CoinitApartmentThreaded = 2;
    internal const uint MfChecked = 0x00000008;
    internal const uint TpmReturnCmd = 0x0100;

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct WNDCLASSEXW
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
    internal struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public fixed byte rgbReserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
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
    internal static partial nint GetModuleHandleW(string? lpModuleName);

    [LibraryImport("ole32.dll")]
    internal static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    internal static partial void CoUninitialize();

    [LibraryImport("user32.dll")]
    internal static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

    [LibraryImport("user32.dll")]
    internal static partial nint LoadImageW(nint hInst, nint name, uint type, int cx, int cy, uint fuLoad);

    [LibraryImport("user32.dll")]
    internal static partial int DrawIconEx(nint hdc, int xLeft, int yTop, nint hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, nint hbrFlickerFreeDraw, uint diFlags);

    [LibraryImport("user32.dll")]
    internal static unsafe partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowExW(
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
    internal static partial nint FindWindowW(string lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    [LibraryImport("user32.dll")]
    internal static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int SystemParametersInfoW(uint uiAction, uint uiParam, RECT* pvParam, uint fWinIni);

    [LibraryImport("dwmapi.dll")]
    internal static unsafe partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, int* pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int GetMessageW(MSG* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int TranslateMessage(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    internal static unsafe partial nint DispatchMessageW(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    internal static partial nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int InvalidateRect(nint hWnd, RECT* lpRect, int bErase);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int GetClientRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    internal static unsafe partial nint BeginPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int EndPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static unsafe partial int DrawTextW(nint hdc, string lpchText, int cchText, RECT* lprc, uint format);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int FillRect(nint hDC, RECT* lprc, nint hbr);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    internal static partial int BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    internal static partial int SetBkMode(nint hdc, int mode);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetTextColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFontW(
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

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreatePen(int iStyle, int cWidth, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial int RoundRect(nint hdc, int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("user32.dll")]
    internal static partial short GetKeyState(int virtualKey);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int AdjustWindowRectExForDpi(RECT* lpRect, uint dwStyle, int bMenu, uint dwExStyle, uint dpi);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("kernel32.dll")]
    internal static partial ushort GetUserDefaultUILanguage();

    [LibraryImport("user32.dll")]
    internal static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int AppendMenuW(nint hMenu, uint uFlags, nint uIDNewItem, string lpNewItem);

    [LibraryImport("user32.dll")]
    internal static partial int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyMenu(nint hMenu);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int ClientToScreen(nint hWnd, POINT* lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int x;
        public int y;
    }
}
