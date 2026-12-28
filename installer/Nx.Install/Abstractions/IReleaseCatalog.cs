// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Domain;

namespace Nx.Install.Abstractions;

/// <summary>Discovers installable Windows release packages for a brand.</summary>
public interface IReleaseCatalog
{
    /// <summary>Returns ordered installable releases for <paramref name="brand"/>.</summary>
    Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken);
}
