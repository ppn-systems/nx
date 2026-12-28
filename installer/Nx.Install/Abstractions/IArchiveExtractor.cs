// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>Extracts release archives safely with Zip-Slip path traversal protection.</summary>
public interface IArchiveExtractor
{
    /// <summary>Extracts <paramref name="archivePath"/> into <paramref name="extractDir"/>.</summary>
    void ExtractSafely(string archivePath, string extractDir);
}
