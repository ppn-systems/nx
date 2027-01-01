// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// The app's value under the Run key of the Windows user, with which it starts in the tray. A member who turns it off
/// in Task Manager keeps it off: Windows remembers that beside the value.
/// </summary>
/// <remarks>
/// Earlier builds wrote a command file into the Startup folder, which shows a console window at every sign-in and fails
/// for a user whose folder has Vietnamese letters. It is removed wherever the value is written or taken away.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class WindowsRunEntry(string keyPath, string earlierFile)
{
    /// <summary>Where Windows looks for what starts with the user.</summary>
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly string _name = Path.GetFileNameWithoutExtension(earlierFile);

    /// <summary>Whether the app starts with the user, by the value or by the file of an earlier build.</summary>
    public bool Exists()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(_name) is not null || File.Exists(earlierFile);
    }

    /// <summary>Starts <paramref name="executablePath"/> with the user.</summary>
    public void Write(string executablePath)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            key.SetValue(_name, $"\"{executablePath}\" {DesktopHost.TrayArgument}");
        }

        File.Delete(earlierFile);
    }

    /// <summary>No longer starts the app with the user.</summary>
    public void Remove()
    {
        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true))
        {
            key?.DeleteValue(_name, throwOnMissingValue: false);
        }

        File.Delete(earlierFile);
    }
}
