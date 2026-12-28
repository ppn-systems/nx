// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Windows Startup folder implementation of <see cref="IStartupRegistrar"/>.</summary>
internal sealed class WindowsStartupRegistrar : IStartupRegistrar
{
    public void SetEntry(string startupWindowsFile, string targetExePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string startupPath = InstallLayoutPolicy.GetWindowsStartupFilePath(startupWindowsFile);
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

    public void SyncEntryIfPresent(string startupWindowsFile, string targetExePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string startupPath = InstallLayoutPolicy.GetWindowsStartupFilePath(startupWindowsFile);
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

    public void RemoveEntry(string startupWindowsFile)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(startupWindowsFile))
        {
            return;
        }

        string path = InstallLayoutPolicy.GetWindowsStartupFilePath(startupWindowsFile);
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
}
