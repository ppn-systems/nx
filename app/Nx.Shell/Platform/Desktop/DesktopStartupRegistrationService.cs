// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Releases.Branding;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// Cross-platform <see cref="IStartupRegistrationService"/> managing user-level autostart entries.
/// </summary>
public sealed class DesktopStartupRegistrationService : IStartupRegistrationService
{
    private readonly string _entryPath;
    private readonly string _executablePath;

    /// <summary>Initializes a new <see cref="DesktopStartupRegistrationService"/>.</summary>
    public DesktopStartupRegistrationService(string? executablePath = null, string? startupDirectoryOverride = null)
    {
        _executablePath = string.IsNullOrWhiteSpace(executablePath)
            ? (Environment.ProcessPath ?? string.Empty)
            : executablePath;

        string dir = ResolveStartupDirectory(startupDirectoryOverride);
        string fileName = ResolveEntryFileName();
        _entryPath = Path.Combine(dir, fileName);
    }

    /// <summary>Resolved startup registration file path.</summary>
    public string EntryPath => _entryPath;

    /// <inheritdoc />
    public bool IsOnByDefault => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public Task<bool> IsRegisteredAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows())
        {
            return Task.FromResult(this.RunEntry().Exists());
        }

        return Task.FromResult(!string.IsNullOrEmpty(_entryPath) && File.Exists(_entryPath));
    }

    /// <inheritdoc />
    public async Task SetRegisteredAsync(bool enabled, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(_entryPath))
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (enabled && !string.IsNullOrWhiteSpace(_executablePath))
                {
                    this.RunEntry().Write(_executablePath);
                }
                else if (!enabled)
                {
                    this.RunEntry().Remove();
                }

                return;
            }

            if (!enabled)
            {
                if (File.Exists(_entryPath))
                {
                    File.Delete(_entryPath);
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(_executablePath))
            {
                return;
            }

            string? parentDir = Path.GetDirectoryName(_entryPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                _ = Directory.CreateDirectory(parentDir);
            }

            string content = this.BuildEntryContent();
            await File.WriteAllBytesAsync(_entryPath, Encoding.UTF8.GetBytes(content), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Keep preferences responsive if OS startup folder is restricted.
        }
    }

    [SupportedOSPlatform("windows")]
    private WindowsRunEntry RunEntry() => new(WindowsRunEntry.RunKey, _entryPath);

    private string BuildEntryContent()
    {
        if (OperatingSystem.IsMacOS())
        {
            string escaped = SecurityElement.Escape(_executablePath) ?? _executablePath;
            return
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
                + "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n"
                + "<plist version=\"1.0\">\n"
                + "<dict>\n"
                + "    <key>Label</key>\n"
                + $"    <string>{SecurityElement.Escape(ClientBrand.StartupMacLabel)}</string>\n"
                + "    <key>ProgramArguments</key>\n"
                + "    <array>\n"
                + $"        <string>{escaped}</string>\n"
                + "    </array>\n"
                + "    <key>RunAtLoad</key>\n"
                + "    <true/>\n"
                + "</dict>\n"
                + "</plist>\n";
        }

        return
            "[Desktop Entry]\n"
            + "Type=Application\n"
            + $"Name={ClientBrand.DisplayName}\n"
            + $"Exec=\"{_executablePath}\"\n"
            + "X-GNOME-Autostart-enabled=true\n";
    }

    private static string ResolveStartupDirectory(string? overrideDirectory)
    {
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return overrideDirectory;
        }

        if (OperatingSystem.IsWindows())
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(home, "Library", "LaunchAgents");
        }

        return Path.Combine(home, ".config", "autostart");
    }

    private static string ResolveEntryFileName()
    {
        if (OperatingSystem.IsWindows())
        {
            return ClientBrand.StartupWindowsFile;
        }

        if (OperatingSystem.IsMacOS())
        {
            return ClientBrand.StartupMacLabel + ".plist";
        }

        return ClientBrand.StartupLinuxFile;
    }
}
