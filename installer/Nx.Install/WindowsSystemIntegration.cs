// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Nx.Install;

/// <summary>Windows registry Add/Remove Programs, Startup sync, and Shell shortcut integration.</summary>
internal static partial class WindowsSystemIntegration
{
    private static readonly Guid s_clsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid s_iidShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid s_iidPersistFile = new("0000010b-0000-0000-C000-000000000046");
    private static readonly Guid s_iidPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid s_pkeyAppUserModelIdFmtId = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const uint PkeyAppUserModelIdPid = 5;
    private const ushort VtLpWstr = 31;
    private const uint ClsctxInprocServer = 1;
    private const uint MoveFileDelayUntilReboot = 0x00000004;

    internal static void RegisterUninstallEntry(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string setupExePath,
        string? defaultServerHost,
        bool machineScope = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = InstallLayout.GetUninstallRegistryKeyPath(brandSlug);
        bool useMachineHive = machineScope && WindowsElevation.IsProcessElevated();
        RegistryKey root = useMachineHive ? Registry.LocalMachine : Registry.CurrentUser;
        using RegistryKey key = root.CreateSubKey(keyPath, writable: true);
        key.SetValue("DisplayName", displayName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", version, RegistryValueKind.String);
        key.SetValue("Publisher", storageCompany, RegistryValueKind.String);
        key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("InstallDate", DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture), RegistryValueKind.String);
        if (!string.IsNullOrWhiteSpace(defaultServerHost))
        {
            key.SetValue("URLInfoAbout", $"https://{defaultServerHost.Trim()}", RegistryValueKind.String);
        }

        key.SetValue("UninstallString", $"\"{setupExePath}\" --uninstall --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{setupExePath}\" --uninstall --silent --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", EstimateDirectoryKilobytes(installDir), RegistryValueKind.DWord);

        if (useMachineHive)
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    internal static bool HasMachineUninstallEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(InstallLayout.GetUninstallRegistryKeyPath(brandSlug), writable: false);
        return key is not null;
    }

    internal static bool HasAnyCustomUninstallEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        string keyPath = InstallLayout.GetUninstallRegistryKeyPath(brandSlug);
        using RegistryKey? hkcu = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        if (hkcu is not null)
        {
            return true;
        }

        using RegistryKey? hklm = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
        return hklm is not null;
    }

    internal static void RemoveUninstallEntry(string brandSlug)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = InstallLayout.GetUninstallRegistryKeyPath(brandSlug);
        Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        if (WindowsElevation.IsProcessElevated())
        {
            Registry.LocalMachine.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    internal static void SetStartupEntry(string startupWindowsFile, string targetExePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string startupPath = InstallLayout.GetWindowsStartupFilePath(startupWindowsFile);
        try
        {
            string? dir = Path.GetDirectoryName(startupPath);
            if (!string.IsNullOrEmpty(dir))
            {
                _ = Directory.CreateDirectory(dir);
            }

            string content = $"@echo off\r\nstart \"\" \"{targetExePath}\"\r\n";
            File.WriteAllBytes(startupPath, Encoding.UTF8.GetBytes(content));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    internal static void SyncStartupEntryIfPresent(string startupWindowsFile, string targetExePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string startupPath = InstallLayout.GetWindowsStartupFilePath(startupWindowsFile);
        if (!File.Exists(startupPath))
        {
            return;
        }

        try
        {
            string content = $"@echo off\r\nstart \"\" \"{targetExePath}\"\r\n";
            File.WriteAllBytes(startupPath, Encoding.UTF8.GetBytes(content));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    internal static void RemoveStartupEntry(string startupWindowsFile)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        TryDeleteFile(InstallLayout.GetWindowsStartupFilePath(startupWindowsFile));
    }

    internal static void CreateShortcuts(
        string displayName,
        string targetExePath,
        string installDir,
        string? appUserModelId,
        bool createStartMenu = true,
        bool createDesktop = true,
        bool allUsers = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        bool useAllUsers = allUsers && WindowsElevation.IsProcessElevated();

        if (createStartMenu)
        {
            string startMenuLink = InstallLayout.GetStartMenuShortcutPath(displayName, useAllUsers);
            string? startMenuDir = Path.GetDirectoryName(startMenuLink);
            if (!string.IsNullOrEmpty(startMenuDir))
            {
                _ = Directory.CreateDirectory(startMenuDir);
            }

            TryCreateShortcut(startMenuLink, targetExePath, installDir, displayName, appUserModelId);
        }

        if (createDesktop)
        {
            TryCreateShortcut(InstallLayout.GetDesktopShortcutPath(displayName, useAllUsers), targetExePath, installDir, displayName, appUserModelId: null);
        }
    }

    internal static void RemoveShortcuts(string displayName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        RemoveShortcutsForScope(displayName, allUsers: false);
        if (WindowsElevation.IsProcessElevated())
        {
            RemoveShortcutsForScope(displayName, allUsers: true);
        }
    }

    private static void RemoveShortcutsForScope(string displayName, bool allUsers)
    {
        TryDeleteFile(InstallLayout.GetDesktopShortcutPath(displayName, allUsers));

        string startMenuLink = InstallLayout.GetStartMenuShortcutPath(displayName, allUsers);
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

    internal static void ScheduleDeleteOnReboot(string filePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        _ = MoveFileExW(filePath, null, MoveFileDelayUntilReboot);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe void TryCreateShortcut(
        string shortcutPath,
        string targetExePath,
        string workingDir,
        string description,
        string? appUserModelId)
    {
        void*** shellLink = null;
        void*** propertyStore = null;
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

            delegate* unmanaged[Stdcall]<void*, Guid*, void**, int> queryInterface =
                (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*shellLink)[0];

            if (!string.IsNullOrWhiteSpace(appUserModelId))
            {
                Guid iidPropStore = s_iidPropertyStore;
                void* propRaw = null;
                if (queryInterface(shellLink, &iidPropStore, &propRaw) == 0 && propRaw != null)
                {
                    propertyStore = (void***)propRaw;
                    PROPERTYKEY pkey = new()
                    {
                        fmtid = s_pkeyAppUserModelIdFmtId,
                        pid = PkeyAppUserModelIdPid,
                    };

                    fixed (char* pAppId = appUserModelId)
                    {
                        PROPVARIANT propVar = new()
                        {
                            vt = VtLpWstr,
                            ptrVal = (nint)pAppId,
                        };

                        delegate* unmanaged[Stdcall]<void*, PROPERTYKEY*, PROPVARIANT*, int> setValue =
                            (delegate* unmanaged[Stdcall]<void*, PROPERTYKEY*, PROPVARIANT*, int>)(*propertyStore)[6];
                        if (setValue(propertyStore, &pkey, &propVar) == 0)
                        {
                            delegate* unmanaged[Stdcall]<void*, int> commit =
                                (delegate* unmanaged[Stdcall]<void*, int>)(*propertyStore)[7];
                            _ = commit(propertyStore);
                        }
                    }
                }
            }

            Guid iidPersist = s_iidPersistFile;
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

            if (propertyStore != null)
            {
                delegate* unmanaged[Stdcall]<void*, uint> releaseStore =
                    (delegate* unmanaged[Stdcall]<void*, uint>)(*propertyStore)[2];
                _ = releaseStore(propertyStore);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public nint ptrVal;
        public nint extraVal;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out nint ppv);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int MoveFileExW(
        string lpExistingFileName,
        string? lpNewFileName,
        uint dwFlags);
}
