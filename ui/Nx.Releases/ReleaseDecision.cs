// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Nx.Releases;

/// <summary>Which artifact of a verified manifest is the one of this build.</summary>
public static class ReleaseDecision
{
    /// <summary>
    /// The architecture a release is chosen for. A 32-bit program runs the 32-bit edition, on whatever Windows; every
    /// other one follows Windows, so that an x64 program on ARM64 moves to an ARM64 build when there is one.
    /// </summary>
    public static Architecture EditionArchitecture(Architecture process, Architecture operatingSystem) =>
        process == Architecture.X86 ? Architecture.X86 : operatingSystem;

    /// <summary>
    /// The Windows targets a program of <paramref name="architecture"/> takes, the preferred one first: x86 takes its
    /// own and no other, ARM64 falls back to x64.
    /// </summary>
    public static IReadOnlyList<string> WindowsTargets(Architecture architecture) =>
        architecture == Architecture.X86 ? ["win-x86"]
        : architecture == Architecture.Arm64 ? ["win-arm64", "win-x64"]
        : ["win-x64"];

    /// <summary>The Windows archive for <paramref name="architecture"/> (<see cref="WindowsTargets"/>).</summary>
    /// <remarks>
    /// Never an installer: a program a person or an app downloads could load a library lying beside it, so the
    /// installer only comes from the MSI or from inside an archive, into a folder administrators alone write.
    /// </remarks>
    public static ReleaseArtifactEntry? SelectWindowsArtifact(ReleaseChannelManifest manifest, Architecture architecture)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        foreach (string target in WindowsTargets(architecture))
        {
            if (manifest.Artifacts.TryGetValue(target, out ReleaseArtifactEntry? artifact))
            {
                return artifact;
            }
        }

        return null;
    }
}
