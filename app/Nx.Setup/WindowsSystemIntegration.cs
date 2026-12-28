// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Nx.Setup;

/// <summary>Windows registry Add/Remove Programs and Shell shortcut integration.</summary>
internal static partial class WindowsSystemIntegration
{
    private static readonly Guid s_clsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid s_iidShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid s_iidPersistFile = new("0000010b-0000-0000-C000-000000000046");
    private const uint ClsctxInprocServer = 1;

    internal static void RegisterUninstallEntry(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string setupExePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = InstallLayout.GetUninstallRegistryKeyPath(brandSlug);
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        key.SetValue("DisplayName", displayName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", version, RegistryValueKind.String);
        key.SetValue("Publisher", storageCompany, RegistryValueKind.String);
        key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{setupExePath}\" --uninstall --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{setupExePath}\" --uninstall --silent --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", EstimateDirectoryKilobytes(installDir), RegistryValueKind.DWord);
    }

    internal static void RemoveUninstallEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Registry.CurrentUser.DeleteSubKeyTree(InstallLayout.GetUninstallRegistryKeyPath(brandSlug), throwOnMissingSubKey: false);
    }

    internal static void CreateShortcuts(string displayName, string targetExePath, string installDir)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string startMenuLink = InstallLayout.GetStartMenuShortcutPath(displayName);
        string? startMenuDir = Path.GetDirectoryName(startMenuLink);
        if (!string.IsNullOrEmpty(startMenuDir))
        {
            _ = Directory.CreateDirectory(startMenuDir);
        }

        TryCreateShortcut(startMenuLink, targetExePath, installDir, displayName);
        TryCreateShortcut(InstallLayout.GetDesktopShortcutPath(displayName), targetExePath, installDir, displayName);
    }

    internal static void RemoveShortcuts(string displayName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        TryDeleteFile(InstallLayout.GetDesktopShortcutPath(displayName));

        string startMenuLink = InstallLayout.GetStartMenuShortcutPath(displayName);
        TryDeleteFile(startMenuLink);
        string? startMenuDir = Path.GetDirectoryName(startMenuLink);
        if (!string.IsNullOrEmpty(startMenuDir) && Directory.Exists(startMenuDir))
        {
            try
            {
                if (Directory.GetFileSystemEntries(startMenuDir).Length == 0)
                {
                    Directory.Delete(startMenuDir, recursive: false);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe void TryCreateShortcut(string shortcutPath, string targetExePath, string workingDir, string description)
    {
        void*** shellLink = null;
        void*** persistFile = null;
        try
        {
            Guid clsid = s_clsidShellLink;
            Guid iidShellLink = s_iidShellLinkW;
            int hr = CoCreateInstance(in clsid, 0, ClsctxInprocServer, in iidShellLink, out nint unkPtr);
            if (hr != 0 || unkPtr == 0)
            {
                return;
            }

            shellLink = (void***)unkPtr;

            // IShellLinkW vtable slots: 7=SetDescription, 9=SetWorkingDirectory, 17=SetIconLocation, 20=SetPath
            fixed (char* pTarget = targetExePath)
            fixed (char* pWorkDir = workingDir)
            fixed (char* pDesc = description)
            {
                delegate* unmanaged[Stdcall]<void*, char*, int> setPath =
                    (delegate* unmanaged[Stdcall]<void*, char*, int>)(*shellLink)[20];
                _ = setPath(shellLink, pTarget);

                delegate* unmanaged[Stdcall]<void*, char*, int> setWorkDir =
                    (delegate* unmanaged[Stdcall]<void*, char*, int>)(*shellLink)[9];
                _ = setWorkDir(shellLink, pWorkDir);

                delegate* unmanaged[Stdcall]<void*, char*, int> setDesc =
                    (delegate* unmanaged[Stdcall]<void*, char*, int>)(*shellLink)[7];
                _ = setDesc(shellLink, pDesc);

                delegate* unmanaged[Stdcall]<void*, char*, int, int> setIcon =
                    (delegate* unmanaged[Stdcall]<void*, char*, int, int>)(*shellLink)[17];
                _ = setIcon(shellLink, pTarget, 0);
            }

            Guid iidPersist = s_iidPersistFile;
            delegate* unmanaged[Stdcall]<void*, Guid*, void**, int> queryInterface =
                (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*shellLink)[0];
            void* persistRaw = null;
            if (queryInterface(shellLink, &iidPersist, &persistRaw) == 0 && persistRaw != null)
            {
                persistFile = (void***)persistRaw;
                fixed (char* pShortcutPath = shortcutPath)
                {
                    // IPersistFile vtable slot 6 = Save(LPCOLESTR pszFileName, BOOL fRemember)
                    delegate* unmanaged[Stdcall]<void*, char*, int, int> save =
                        (delegate* unmanaged[Stdcall]<void*, char*, int, int>)(*persistFile)[6];
                    _ = save(persistFile, pShortcutPath, 1);
                }
            }
        }
        finally
        {
            if (persistFile != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releasePersist =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*persistFile)[2];
                _ = releasePersist(persistFile);
            }

            if (shellLink != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releaseShell =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*shellLink)[2];
                _ = releaseShell(shellLink);
            }
        }
    }

    private static int EstimateDirectoryKilobytes(string installDir)
    {
        if (!Directory.Exists(installDir))
        {
            return 0;
        }

        long totalBytes = 0;
        foreach (string file in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
        {
            try
            {
                totalBytes += new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }
        }

        return (int)Math.Clamp(totalBytes / 1024L, 1L, int.MaxValue);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out nint ppv);
}
