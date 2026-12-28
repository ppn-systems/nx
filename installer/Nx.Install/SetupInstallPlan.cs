// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Updates;

namespace Nx.Install;

/// <summary>Installable release version discovered from the stable manifest or GitHub Releases.</summary>
public sealed record AvailableReleaseOption(
    string Version,
    string Channel,
    bool IsPrerelease,
    string ReleaseNotesUrl,
    ReleaseArtifactEntry Artifact);

/// <summary>Complete installation configuration for a web-install or staged update run.</summary>
public sealed record SetupInstallPlan(
    string InstallDir,
    AvailableReleaseOption SelectedRelease,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcut,
    bool RegisterWindowsStartup,
    bool MachineScope = false);
