// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Platform;

namespace Nx.Shell.Platform.ContentProtection.Abstractions;

/// <summary>Excludes one native window from OS screenshots and recordings.</summary>
internal interface IWindowCaptureExclusion
{
    /// <summary>How strongly the OS honours the exclusion.</summary>
    ContentProtectionLevel Level { get; }

    /// <summary>Sets or clears the exclusion on <paramref name="nativeHandle"/>; returns <see langword="false"/> on failure and never throws.</summary>
    bool TrySet(nint nativeHandle, bool exclude);
}
