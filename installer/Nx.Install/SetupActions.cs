// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Releases;
using Nx.Install.Presentation;

namespace Nx.Install;

/// <summary>The window's side of the composition: the elevated worker, the user's part and the things it opens.</summary>
internal sealed class SetupActions(
    BrandInstallProfile brand,
    InstallLocations locations,
    CachingReleaseCatalog catalog,
    IUninstallRegistry registry,
    IProcessController processes,
    UserCleanup cleanup,
    Func<string, bool, IWorkerProcess?> startWorker,
    Func<IReadOnlyList<string>, int, Box, int> menu) : IWizardActions
{
    // Set once the app was installed or updated: from then on the installer beside the app is the one to elevate.
    private bool _placed;

    public int ChooseFromMenu(IReadOnlyList<string> items, int selected, Box anchor) => menu(items, selected, anchor);

    public Task<IReadOnlyList<ReleasePackage>> LoadReleasesAsync(bool reload, CancellationToken cancellationToken)
    {
        if (reload)
        {
            catalog.Invalidate();
        }

        return catalog.ListAvailableAsync(brand, cancellationToken);
    }

    public string? InstalledVersion() => registry.GetInstalledVersion(brand.Slug);

    public async Task RunAsync(InstallCommand command, bool deleteData, IProgress<InstallProgress> progress, CancellationToken cancellationToken)
    {
        await WorkerChannel.RunElevatedAsync(
            command,
            arguments => startWorker(arguments, _placed),
            progress,
            token => processes.LaunchAsync(locations.ApplicationPath, verify: true, token),
            cancellationToken).ConfigureAwait(false);

        if (command.Operation == InstallOperation.Uninstall)
        {
            cleanup.AfterUninstall(deleteData);
        }
        else
        {
            _placed = true;
            cleanup.AfterInstall(command);
        }
    }

    public bool? StoredLanguageIsVietnamese() => registry.GetSetupLanguage(brand.Slug) switch
    {
        "vi" => true,
        "en" => false,
        _ => null,
    };

    public void StoreLanguage(bool vietnamese) => registry.SetSetupLanguage(brand.Slug, vietnamese ? "vi" : "en");

    public void Launch()
    {
        // After an update that did not happen, the app may still be the earlier per-user one.
        string path = File.Exists(locations.ApplicationPath)
            ? locations.ApplicationPath
            : Path.Combine(locations.EarlierUserDirectory, brand.ExecutableFileName);
        if (File.Exists(path))
        {
            _ = processes.LaunchAsync(path, verify: false, CancellationToken.None);
        }
    }

    public void ShowTerms()
    {
        string path = Path.Combine(Path.GetTempPath(), brand.AssemblyName + "-terms.txt");
        File.WriteAllText(path, LegalTerms.Render(brand), Encoding.UTF8);

        // Through the same door as the app: an elevated window must not open it with the user's handler as administrator.
        _ = processes.LaunchAsync(path, verify: false, CancellationToken.None);
    }
}
