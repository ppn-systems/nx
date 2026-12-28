// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nx.Install.Domain;

/// <summary>Operation requested from the standalone installer binary.</summary>
public enum InstallOperation
{
    /// <summary>Download and install the latest release from the brand channel.</summary>
    Install = 0,

    /// <summary>Apply an already downloaded and verified update archive.</summary>
    ApplyStaged = 1,

    /// <summary>Uninstall the application while preserving encrypted local user data.</summary>
    Uninstall = 2,
}

/// <summary>Parsed command-line options for <c>Nx.Install</c>.</summary>
public sealed record InstallCommand(
    InstallOperation Operation,
    bool Silent,
    string InstallDir,
    string? StagedZipPath,
    int WaitPid,
    string? TargetVersion,
    bool LaunchAfter,
    bool Confirmed = false,
    bool MachineScope = false)
{
    /// <summary>Parses command-line arguments into an <see cref="InstallCommand"/> value object.</summary>
    public static InstallCommand Parse(string[] args, string defaultInstallDir)
    {
        ArgumentNullException.ThrowIfNull(args);
        InstallOperation operation = InstallOperation.Install;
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
                operation = InstallOperation.Install;
            }
            else if (string.Equals(arg, "--apply-staged", StringComparison.OrdinalIgnoreCase))
            {
                operation = InstallOperation.ApplyStaged;
            }
            else if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                operation = InstallOperation.Uninstall;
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

        if (InstallLayoutPolicy.IsUnderProgramFiles(installDir))
        {
            machineScope = true;
        }

        return new InstallCommand(operation, silent, installDir, stagedZipPath, waitPid, targetVersion, launchAfter, confirmed, machineScope);
    }

    /// <summary>Serializes deterministic CLI flags for UAC elevation hand-off of an interactive install.</summary>
    public string ToElevatedInstallArguments(Func<string, string> quoteArgument)
    {
        ArgumentNullException.ThrowIfNull(quoteArgument);

        List<string> args = ["--install"];
        if (!string.IsNullOrWhiteSpace(this.TargetVersion))
        {
            args.Add($"--version {quoteArgument(this.TargetVersion)}");
        }

        if (!string.IsNullOrWhiteSpace(this.InstallDir))
        {
            args.Add($"--install-dir {quoteArgument(this.InstallDir)}");
        }

        if (this.MachineScope)
        {
            args.Add("--machine-scope 1");
        }

        if (!this.LaunchAfter)
        {
            args.Add("--no-launch");
        }

        if (this.Silent)
        {
            args.Add("--silent");
        }

        args.Add("--confirmed");
        return string.Join(' ', args);
    }
}
