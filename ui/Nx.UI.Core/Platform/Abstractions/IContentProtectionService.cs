// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Platform port that keeps the app window out of screenshots and recordings while a protected room is open.
/// This is deterrence, not DRM: a second camera always works.
/// </summary>
public interface IContentProtectionService
{
    /// <summary>How strongly this platform can block capture.</summary>
    ContentProtectionLevel Level { get; }

    /// <summary>
    /// Turns protection on or off. Idempotent, safe to call from any thread; <c>false</c> must restore the unprotected state.
    /// </summary>
    /// <param name="isProtected">Whether capture must be blocked now.</param>
    /// <param name="coverText">Localized sentence a platform may show over hidden content.</param>
    void SetProtected(bool isProtected, string coverText);
}
