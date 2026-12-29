// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Domain;

/// <summary>What the installer is doing. The window puts it into words.</summary>
public enum InstallStage
{
    /// <summary>Asking which releases exist.</summary>
    Checking = 0,

    /// <summary>Downloading the release.</summary>
    Downloading = 1,

    /// <summary>Downloading again after a failed attempt.</summary>
    Retrying = 2,

    /// <summary>Checking the archive against the release catalogue.</summary>
    Verifying = 3,

    /// <summary>Unpacking.</summary>
    Extracting = 4,

    /// <summary>Closing the running app and removing an earlier installation.</summary>
    Stopping = 5,

    /// <summary>Putting the files in place.</summary>
    Placing = 6,

    /// <summary>Trying whether the new version starts.</summary>
    Starting = 7,

    /// <summary>Registering with Windows.</summary>
    Registering = 8,

    /// <summary>Removing the app.</summary>
    Removing = 9,

    /// <summary>Removing the installation of an earlier MSI. It cannot be cancelled from here on.</summary>
    RemovingEarlier = 10,
}

/// <summary>One report of the running operation.</summary>
public readonly record struct InstallProgress(
    InstallStage Stage,
    double Fraction,
    long DoneBytes = 0,
    long TotalBytes = 0,
    double BytesPerSecond = 0,
    int Attempt = 0);
