// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Platform;

// Client interfaces must live in a *.Abstractions namespace (architecture rule); this prompt-declared path keeps the file beside its implementations.
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Nx.Shell.Platform.ContentProtection.Abstractions.Abstractions;
#pragma warning restore IDE0130

/// <summary>Excludes one native window from OS screenshots and recordings.</summary>
internal interface IWindowCaptureExclusion
{
    /// <summary>How strongly the OS honours the exclusion.</summary>
    ContentProtectionLevel Level { get; }

    /// <summary>Sets or clears the exclusion on <paramref name="nativeHandle"/>; returns <see langword="false"/> on failure and never throws.</summary>
    bool TrySet(nint nativeHandle, bool exclude);
}
