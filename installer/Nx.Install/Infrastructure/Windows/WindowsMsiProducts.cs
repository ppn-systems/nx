// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nx.Install.Abstractions;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Windows Installer through <c>msi.dll</c> and <c>msiexec.exe</c>.</summary>
internal sealed partial class WindowsMsiProducts : IMsiProducts
{
    // 3010: removed, and a file in use goes at the next restart.
    private const int RestartRequired = 3010;

    public IReadOnlyList<string> FindRelated(Guid upgradeCode)
    {
        List<string> products = [];
        if (!OperatingSystem.IsWindows())
        {
            return products;
        }

        char[] buffer = new char[39];
        string code = upgradeCode.ToString("B").ToUpperInvariant();
        for (uint index = 0; MsiEnumRelatedProductsW(code, 0, index, buffer) == 0; index++)
        {
            products.Add(new string(buffer, 0, 38));
        }

        return products;
    }

    public string? GetSetupProductCode(string brandSlug, bool otherView)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        RegistryView view = Environment.Is64BitProcess != otherView ? RegistryView.Registry64 : RegistryView.Registry32;
        using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using RegistryKey? key = root.OpenSubKey($@"Software\PPNSystems\{brandSlug}\Setup", writable: false);
        return key?.GetValue("ProductCode") as string;
    }

    public void Uninstall(string productCode)
    {
        ProcessStartInfo start = new()
        {
            FileName = Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
            WorkingDirectory = Environment.SystemDirectory,
        };
        start.ArgumentList.Add("/x");
        start.ArgumentList.Add(productCode);
        start.ArgumentList.Add("/qn");
        start.ArgumentList.Add("/norestart");

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("msiexec did not start.");
        process.WaitForExit();
        if (process.ExitCode is not (0 or RestartRequired))
        {
            throw new InvalidOperationException($"Removing the earlier installation failed with code {process.ExitCode}.");
        }
    }

    [LibraryImport("msi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint MsiEnumRelatedProductsW(string upgradeCode, uint reserved, uint index, [Out] char[] productBuffer);
}
