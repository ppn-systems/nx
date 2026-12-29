// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Domain;
using Nx.Install.Presentation;

namespace Nx.Install.Abstractions;

/// <summary>What the window asks of the rest of the installer.</summary>
internal interface IWizardActions
{
    /// <summary>The published releases; <paramref name="reload"/> asks the server again.</summary>
    Task<IReadOnlyList<ReleasePackage>> LoadReleasesAsync(bool reload, CancellationToken cancellationToken);

    /// <summary>The installed version, if any.</summary>
    string? InstalledVersion();

    /// <summary>Runs <paramref name="command"/> elevated, then does the user's part.</summary>
    Task RunAsync(InstallCommand command, bool deleteData, IProgress<InstallProgress> progress, CancellationToken cancellationToken);

    /// <summary>The language the user last installed with, else <see langword="null"/>.</summary>
    bool? StoredLanguageIsVietnamese();

    /// <summary>Keeps the language of this installation for its updates and its removal.</summary>
    void StoreLanguage(bool vietnamese);

    /// <summary>Starts the installed app as the signed-in user.</summary>
    void Launch();

    /// <summary>Shows the English terms.</summary>
    void ShowTerms();

    /// <summary>Offers <paramref name="items"/> in a menu under <paramref name="anchor"/>; returns -1 when none was chosen.</summary>
    int ChooseFromMenu(IReadOnlyList<string> items, int selected, Box anchor);
}
