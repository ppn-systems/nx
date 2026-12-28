// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;

namespace Nx.Setup;

/// <summary>Entry point for the standalone per-brand Windows installer, updater, and uninstaller.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string defaultInstallDir = InstallLayout.GetDefaultInstallDirectory(ClientBrand.AssemblyName);
        SetupCommandOptions options = SetupCommandOptions.Parse(args, defaultInstallDir);
        SetupInstallerEngine engine = new();

        if (options.Silent || !OperatingSystem.IsWindows())
        {
            return RunHeadlessAsync(engine, options).GetAwaiter().GetResult();
        }

        return WindowsSetupWindow.Run((progress, ct) => ExecuteAsync(engine, options, progress, ct));
    }

    private static async Task<int> RunHeadlessAsync(SetupInstallerEngine engine, SetupCommandOptions options)
    {
        try
        {
            await ExecuteAsync(engine, options, progress: null, CancellationToken.None).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task ExecuteAsync(
        SetupInstallerEngine engine,
        SetupCommandOptions options,
        IProgress<(string Message, double Progress)>? progress,
        CancellationToken cancellationToken)
    {
        switch (options.Mode)
        {
            case SetupMode.Install:
                _ = await engine.InstallFromManifestAsync(options, progress, cancellationToken).ConfigureAwait(false);
                break;

            case SetupMode.ApplyStaged:
                await engine.ApplyStagedUpdateAsync(options, progress, cancellationToken).ConfigureAwait(false);
                break;

            case SetupMode.Uninstall:
                await engine.UninstallAsync(options, progress, cancellationToken).ConfigureAwait(false);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(options));
        }
    }
}
