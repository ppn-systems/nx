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
        string defaultInstallDir = OperatingSystem.IsWindows() && WindowsElevation.IsProcessElevated()
            ? InstallLayout.GetMachineInstallDirectory(ClientBrand.AssemblyName)
            : InstallLayout.GetDefaultInstallDirectory(ClientBrand.AssemblyName);
        SetupCommandOptions options = SetupCommandOptions.Parse(args, defaultInstallDir);

        if (OperatingSystem.IsWindows() && options.Mode == SetupMode.Uninstall && !options.Silent && !options.Confirmed)
        {
            if (!WindowsSetupWindow.ConfirmUninstall())
            {
                return 0;
            }
        }

        if (OperatingSystem.IsWindows()
            && (options.Mode is SetupMode.ApplyStaged or SetupMode.Uninstall
                || (options.Mode == SetupMode.Install && options.Silent))
            && !WindowsElevation.IsProcessElevated()
            && (options.MachineScope || WindowsElevation.RequiresElevation(options.InstallDir)))
        {
            string forwardedArgs = BuildForwardedArguments(args, appendConfirmed: options.Mode == SetupMode.Uninstall && !options.Confirmed);
            return WindowsElevation.TryStartElevated(forwardedArgs, out _) ? 0 : 1;
        }

        using Mutex singleInstance = new(initiallyOwned: false, InstallLayout.GetSetupMutexName(ClientBrand.Slug));
        bool acquired = false;
        try
        {
            TimeSpan wait = options.Mode is SetupMode.Install or SetupMode.ResumePlan ? TimeSpan.Zero : TimeSpan.FromSeconds(10);
            try
            {
                acquired = singleInstance.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                if (OperatingSystem.IsWindows() && !options.Silent)
                {
                    WindowsSetupWindow.FocusExistingWindow();
                }

                return 0;
            }

            SetupInstallerEngine engine = new();
            if (options.Silent || !OperatingSystem.IsWindows())
            {
                return RunHeadlessAsync(engine, options).GetAwaiter().GetResult();
            }

            if (options.Mode is SetupMode.Install or SetupMode.ResumePlan)
            {
                return WindowsSetupWizardWindow.Run(engine, options);
            }

            return WindowsSetupWindow.Run((progress, ct) => ExecuteAsync(engine, options, progress, ct));
        }
        finally
        {
            if (acquired)
            {
                singleInstance.ReleaseMutex();
            }
        }
    }

    private static string BuildForwardedArguments(string[] args, bool appendConfirmed)
    {
        string joined = string.Join(' ', Array.ConvertAll(args, WindowsElevation.QuoteArgument));
        if (!appendConfirmed)
        {
            return joined;
        }

        return string.IsNullOrEmpty(joined) ? "--confirmed" : $"{joined} --confirmed";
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
            await Console.Error.WriteLineAsync(SetupStrings.FormatError(ex, ClientBrand.DisplayName)).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task ExecuteAsync(
        SetupInstallerEngine engine,
        SetupCommandOptions options,
        IProgress<SetupProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        switch (options.Mode)
        {
            case SetupMode.Install:
            case SetupMode.ResumePlan:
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
