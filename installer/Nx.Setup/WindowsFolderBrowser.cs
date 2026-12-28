// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nx.Setup;

/// <summary>Native AOT Windows 11 folder picker (<c>IFileOpenDialog</c>) and disk free-space query.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsFolderBrowser
{
    private static readonly Guid s_clsidFileOpenDialog = new("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
    private static readonly Guid s_iidFileOpenDialog = new("d57c7288-d4ad-4768-be02-9d969532d960");
    private static readonly Guid s_iidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private const uint ClsctxInprocServer = 1;
    private const uint FosPickFolders = 0x00000020;
    private const uint FosForceFileSystem = 0x00000040;
    private const uint FosPathMustExist = 0x00000800;
    private const uint SigdnFileSysPath = 0x80058000;

    internal static unsafe string? BrowseForFolder(nint ownerHwnd, string title, string initialDirectory)
    {
        void*** dialog = null;
        void*** initialItem = null;
        void*** resultItem = null;
        nint pathPtr = 0;

        try
        {
            Guid clsid = s_clsidFileOpenDialog;
            Guid iid = s_iidFileOpenDialog;
            if (CoCreateInstance(in clsid, 0, ClsctxInprocServer, in iid, out nint dialogPtr) != 0 || dialogPtr == 0)
            {
                return null;
            }

            dialog = (void***)dialogPtr;

            // IFileOpenDialog vtable: 3=Show, 9=SetOptions, 10=GetOptions, 12=SetFolder, 17=SetTitle, 20=GetResult
            delegate* unmanaged[Stdcall]<void*, uint*, int> getOptions =
                (delegate* unmanaged[Stdcall]<void*, uint*, int>)(*dialog)[10];
            uint options = 0;
            if (getOptions(dialog, &options) == 0)
            {
                delegate* unmanaged[Stdcall]<void*, uint, int> setOptions =
                    (delegate* unmanaged[Stdcall]<void*, uint, int>)(*dialog)[9];
                _ = setOptions(dialog, options | FosPickFolders | FosForceFileSystem | FosPathMustExist);
            }

            fixed (char* pTitle = title)
            {
                delegate* unmanaged[Stdcall]<void*, char*, int> setTitle =
                    (delegate* unmanaged[Stdcall]<void*, char*, int>)(*dialog)[17];
                _ = setTitle(dialog, pTitle);
            }

            string? existingAnchor = FindExistingDirectoryAnchor(initialDirectory);
            if (!string.IsNullOrEmpty(existingAnchor))
            {
                Guid iidShellItem = s_iidShellItem;
                if (SHCreateItemFromParsingName(existingAnchor, 0, in iidShellItem, out nint itemPtr) == 0 && itemPtr != 0)
                {
                    initialItem = (void***)itemPtr;
                    delegate* unmanaged[Stdcall]<void*, void*, int> setFolder =
                        (delegate* unmanaged[Stdcall]<void*, void*, int>)(*dialog)[12];
                    _ = setFolder(dialog, initialItem);
                }
            }

            delegate* unmanaged[Stdcall]<void*, nint, int> show =
                (delegate* unmanaged[Stdcall]<void*, nint, int>)(*dialog)[3];
            if (show(dialog, ownerHwnd) != 0)
            {
                return null;
            }

            delegate* unmanaged[Stdcall]<void*, void**, int> getResult =
                (delegate* unmanaged[Stdcall]<void*, void**, int>)(*dialog)[20];
            void* resultRaw = null;
            if (getResult(dialog, &resultRaw) != 0 || resultRaw == null)
            {
                return null;
            }

            resultItem = (void***)resultRaw;
            delegate* unmanaged[Stdcall]<void*, uint, nint*, int> getDisplayName =
                (delegate* unmanaged[Stdcall]<void*, uint, nint*, int>)(*resultItem)[5];
            if (getDisplayName(resultItem, SigdnFileSysPath, &pathPtr) == 0 && pathPtr != 0)
            {
                return Marshal.PtrToStringUni(pathPtr);
            }

            return null;
        }
        finally
        {
            if (pathPtr != 0)
            {
                CoTaskMemFree(pathPtr);
            }

            if (resultItem != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releaseResult =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*resultItem)[2];
                _ = releaseResult(resultItem);
            }

            if (initialItem != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releaseInitial =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*initialItem)[2];
                _ = releaseInitial(initialItem);
            }

            if (dialog != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releaseDialog =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*dialog)[2];
                _ = releaseDialog(dialog);
            }
        }
    }

    internal static bool TryGetFreeDiskBytes(string? path, out ulong freeBytes)
    {
        freeBytes = 0;
        string? anchor = FindExistingDirectoryAnchor(path);
        if (string.IsNullOrEmpty(anchor))
        {
            return false;
        }

        return GetDiskFreeSpaceExW(anchor, out freeBytes, out ulong _, out ulong _) != 0;
    }

    private static string? FindExistingDirectoryAnchor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            string? current = Path.GetFullPath(path.Trim());
            while (!string.IsNullOrEmpty(current))
            {
                if (Directory.Exists(current))
                {
                    return current;
                }

                current = Path.GetDirectoryName(current);
            }

            return Path.GetPathRoot(path.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(nint pv);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string pszPath, nint pbc, in Guid riid, out nint ppv);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetDiskFreeSpaceExW(
        string lpDirectoryName,
        out ulong lpFreeBytesAvailableToCaller,
        out ulong lpTotalNumberOfBytes,
        out ulong lpTotalNumberOfFreeBytes);
}
