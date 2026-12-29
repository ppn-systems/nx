// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nx.Install.Domain;

/// <summary>Operation requested from the installer.</summary>
public enum InstallOperation
{
    /// <summary>Download and install a release.</summary>
    Install = 0,

    /// <summary>Apply the update archive the app downloaded.</summary>
    ApplyStaged = 1,

    /// <summary>Remove the app. The member's data stays.</summary>
    Uninstall = 2,
}

/// <summary>Parsed command line. An argument that is not known is ignored; no argument names a folder to install into.</summary>
public sealed record InstallCommand(InstallOperation Operation)
{
    /// <summary>No window: for administrators, from an elevated prompt.</summary>
    public bool Silent { get; init; }

    /// <summary>The release to install, or <see langword="null"/> for the newest stable one.</summary>
    public string? TargetVersion { get; init; }

    /// <summary>The archive the app downloaded, for <see cref="InstallOperation.ApplyStaged"/>.</summary>
    public string? StagedZipPath { get; init; }

    /// <summary>The app's process to wait for before its files are replaced.</summary>
    public int WaitPid { get; init; }

    /// <summary>Whether to create the desktop shortcut.</summary>
    public bool DesktopShortcut { get; init; } = true;

    /// <summary>Whether to create the Start menu shortcut.</summary>
    public bool StartMenuShortcut { get; init; } = true;

    /// <summary>Set on the elevated process that has no window and answers over <see cref="PipeName"/>.</summary>
    public bool Worker { get; init; }

    /// <summary>The pipe of the window that started the worker.</summary>
    public string? PipeName { get; init; }

    /// <summary>Set on the copy of the uninstaller that runs from the temporary folder.</summary>
    public bool FromTemp { get; init; }

    // In the order of InstallOperation.
    private static readonly string[] s_operationFlags = ["--install", "--apply-staged", "--uninstall"];

    /// <summary>Parses command-line arguments.</summary>
    public static InstallCommand Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        InstallCommand command = new(InstallOperation.Install);
        for (int i = 0; i < args.Count; i++)
        {
            string? value = i + 1 < args.Count ? args[i + 1] : null;
            switch (args[i].ToLowerInvariant())
            {
                case "--install":
                    command = command with { Operation = InstallOperation.Install };
                    break;
                case "--apply-staged":
                    command = command with { Operation = InstallOperation.ApplyStaged };
                    break;
                case "--uninstall":
                    command = command with { Operation = InstallOperation.Uninstall };
                    break;
                case "--silent" or "/s":
                    command = command with { Silent = true };
                    break;
                case "--no-desktop-shortcut":
                    command = command with { DesktopShortcut = false };
                    break;
                case "--no-start-menu-shortcut":
                    command = command with { StartMenuShortcut = false };
                    break;
                case "--worker":
                    command = command with { Worker = true };
                    break;
                case "--from-temp":
                    command = command with { FromTemp = true };
                    break;
                case "--pipe" when value is not null:
                    command = command with { PipeName = value };
                    i++;
                    break;
                case "--version" when value is not null:
                    command = command with { TargetVersion = value };
                    i++;
                    break;
                case "--staged-zip" when value is not null:
                    command = command with { StagedZipPath = value };
                    i++;
                    break;
                case "--wait-pid" when value is not null:
                    _ = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid);
                    command = command with { WaitPid = pid };
                    i++;
                    break;
                default:
                    break;
            }
        }

        return command;
    }

    /// <summary>The command line that <see cref="Parse"/> reads back into this command.</summary>
    public string ToArguments()
    {
        List<string> args =
        [
            s_operationFlags[(int)this.Operation],
        ];
        AddFlag(args, this.Worker, "--worker");
        AddFlag(args, this.Silent, "--silent");
        AddFlag(args, this.FromTemp, "--from-temp");
        AddFlag(args, !this.DesktopShortcut, "--no-desktop-shortcut");
        AddFlag(args, !this.StartMenuShortcut, "--no-start-menu-shortcut");
        AddValue(args, "--pipe", this.PipeName);
        AddValue(args, "--version", this.TargetVersion);
        AddValue(args, "--staged-zip", this.StagedZipPath);
        if (this.WaitPid > 0)
        {
            args.Add("--wait-pid " + this.WaitPid.ToString(CultureInfo.InvariantCulture));
        }

        return string.Join(' ', args);
    }

    private static void AddFlag(List<string> args, bool set, string flag)
    {
        if (set)
        {
            args.Add(flag);
        }
    }

    private static void AddValue(List<string> args, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            args.Add($"{name} {Quote(value)}");
        }
    }

    // As CommandLineToArgvW reads it: backslashes count only before a quote.
    private static string Quote(string value)
    {
        string escaped = value.Replace("\"", "\\\"", StringComparison.Ordinal);
        int trailing = escaped.Length - escaped.TrimEnd('\\').Length;
        return $"\"{escaped}{new string('\\', trailing)}\"";
    }
}
