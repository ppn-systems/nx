// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Releases;

/// <summary>Decorator over <see cref="IReleaseCatalog"/> that caches the latest non-empty release list per brand.</summary>
public sealed class CachingReleaseCatalog : IReleaseCatalog
{
    private readonly IReleaseCatalog _inner;
    private readonly Lock _gate = new();
    private string? _cachedSlug;
    private IReadOnlyList<ReleasePackage>? _cachedPackages;

    /// <summary>Initializes a new <see cref="CachingReleaseCatalog"/>.</summary>
    public CachingReleaseCatalog(IReleaseCatalog inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);

        lock (_gate)
        {
            if (string.Equals(_cachedSlug, brand.Slug, StringComparison.OrdinalIgnoreCase)
                && _cachedPackages is { Count: > 0 })
            {
                return _cachedPackages;
            }
        }

        IReadOnlyList<ReleasePackage> fetched = await _inner.ListAvailableAsync(brand, cancellationToken).ConfigureAwait(false);
        if (fetched.Count > 0)
        {
            lock (_gate)
            {
                _cachedSlug = brand.Slug;
                _cachedPackages = fetched;
            }
        }

        return fetched;
    }

    /// <summary>Clears any cached release list so the next query fetches fresh data.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _cachedSlug = null;
            _cachedPackages = null;
        }
    }
}
