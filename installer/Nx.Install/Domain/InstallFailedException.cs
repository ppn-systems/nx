// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Install.Domain;

/// <summary>Why an operation did not finish. The window puts it into words.</summary>
public enum InstallFailure
{
    /// <summary>Anything else; the message is shown.</summary>
    Unexpected = 0,

    /// <summary>The release channel or the download server could not be reached.</summary>
    Network = 1,

    /// <summary>No release for Windows is published.</summary>
    NoPackage = 2,

    /// <summary>The version asked for is not published.</summary>
    VersionNotOffered = 3,

    /// <summary>The archive is not the one the release catalogue names.</summary>
    ArchiveRejected = 4,

    /// <summary>The new version did not start; the earlier one was put back.</summary>
    DidNotStart = 5,

    /// <summary>A silent run without administrator rights.</summary>
    NeedsElevation = 6,

    /// <summary>The administrator prompt was refused.</summary>
    ElevationRefused = 7,

    /// <summary>Another installation or removal is running.</summary>
    AlreadyRunning = 8,

    /// <summary>The earlier version could not be put back whole; the detail is the folder of its copy.</summary>
    NotRestored = 9,

    /// <summary>A 32-bit installer outside a protected folder, with none installed to elevate in its place.</summary>
    NeedsMsi = 10,
}

/// <summary>An operation that ended without doing what was asked.</summary>
public sealed class InstallFailedException : Exception
{
    /// <summary>Initializes a new <see cref="InstallFailedException"/>.</summary>
    public InstallFailedException(InstallFailure failure, string detail = "")
        : base(detail) => this.Failure = failure;

    /// <summary>Why.</summary>
    public InstallFailure Failure { get; }
}
