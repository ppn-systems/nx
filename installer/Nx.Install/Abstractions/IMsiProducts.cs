// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Install.Abstractions;

/// <summary>The Windows Installer products of one brand.</summary>
public interface IMsiProducts
{
    /// <summary>Product codes installed with <paramref name="upgradeCode"/>.</summary>
    IReadOnlyList<string> FindRelated(Guid upgradeCode);

    /// <summary>
    /// The product code the small MSI wrote down, which tells it apart from the earlier MSI that held the app.
    /// <paramref name="otherView"/> reads the registry view of the other bitness: the MSI is a 32-bit package, and
    /// an earlier one was 64-bit.
    /// </summary>
    string? GetSetupProductCode(string brandSlug, bool otherView);

    /// <summary>Removes a product quietly.</summary>
    void Uninstall(string productCode);
}
