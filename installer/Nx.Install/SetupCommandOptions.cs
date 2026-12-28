// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Install;

/// <summary>Execution mode for <c>Nx.Install</c>.</summary>
public enum SetupMode
{
    /// <summary>Download and install the latest release from the brand channel.</summary>
    Install = 0,

    /// <summary>Apply an already downloaded and verified update archive.</summary>
    ApplyStaged = 1,

    /// <summary>Uninstall the application while preserving encrypted local user data.</summary>
    Uninstall = 2,
}

/// <summary>Parsed command-line options for the standalone installer.</summary>
public sealed record SetupCommandOptions(
    SetupMode Mode,
    bool Silent,
    string InstallDir,
    string? StagedZipPath,
    int WaitPid,
    string? TargetVersion,
    bool LaunchAfter,
    bool Confirmed = false,
    bool MachineScope = false)
{
    /// <summary>Parses command-line arguments into <see cref="SetupCommandOptions"/>.</summary>
    public static SetupCommandOptions Parse(string[] args, string defaultInstallDir)
    {
        ArgumentNullException.ThrowIfNull(args);
        SetupMode mode = SetupMode.Install;
        bool silent = false;
        string installDir = defaultInstallDir;
        string? stagedZipPath = null;
        int waitPid = 0;
        string? targetVersion = null;
        bool launchAfter = true;
        bool confirmed = false;
        bool machineScope = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--install", StringComparison.OrdinalIgnoreCase))
            {
                mode = SetupMode.Install;
            }
            else if (string.Equals(arg, "--apply-staged", StringComparison.OrdinalIgnoreCase))
            {
                mode = SetupMode.ApplyStaged;
            }
            else if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                mode = SetupMode.Uninstall;
                launchAfter = false;
            }
            else if (string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(arg, "/S", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
            }
            else if (string.Equals(arg, "--no-launch", StringComparison.OrdinalIgnoreCase))
            {
                launchAfter = false;
            }
            else if (string.Equals(arg, "--install-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                installDir = args[++i];
            }
            else if (string.Equals(arg, "--staged-zip", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                stagedZipPath = args[++i];
            }
            else if (string.Equals(arg, "--wait-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                _ = int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out waitPid);
            }
            else if (string.Equals(arg, "--version", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                targetVersion = args[++i];
            }
            else if (string.Equals(arg, "--confirmed", StringComparison.OrdinalIgnoreCase))
            {
                confirmed = true;
            }
            else if (string.Equals(arg, "--machine-scope", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                string value = args[++i];
                machineScope = string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        if (InstallLayout.IsUnderProgramFiles(installDir))
        {
            machineScope = true;
        }

        return new SetupCommandOptions(mode, silent, installDir, stagedZipPath, waitPid, targetVersion, launchAfter, confirmed, machineScope);
    }
}
