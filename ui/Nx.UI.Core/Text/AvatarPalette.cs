// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Text;

/// <summary>
/// Deterministic palette index derivation for member and room avatars and labels.
/// </summary>
public static class AvatarPalette
{
    /// <summary>Default number of avatar gradient buckets.</summary>
    public const int DefaultBucketCount = 6;

    /// <summary>Computes a non-negative palette index in <c>[0, bucketCount)</c> from <paramref name="id"/>.</summary>
    public static int FromId(Guid id, int bucketCount = DefaultBucketCount)
        => bucketCount <= 0 ? 0 : (int)((uint)id.GetHashCode() % (uint)bucketCount);

    /// <summary>Normalizes an arbitrary <paramref name="index"/> into <c>[0, bucketCount)</c> without <see cref="OverflowException"/>.</summary>
    public static int NormalizeIndex(int index, int bucketCount = DefaultBucketCount)
        => bucketCount <= 0 ? 0 : (int)((uint)index % (uint)bucketCount);
}
