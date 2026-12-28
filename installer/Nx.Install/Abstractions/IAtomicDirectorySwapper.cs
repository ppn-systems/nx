// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>Performs atomic backup, commit, rollback, and cleanup operations on an installation directory.</summary>
public interface IAtomicDirectorySwapper
{
    /// <summary>Moves current binaries in <paramref name="installDir"/> into <paramref name="backupDir"/>.</summary>
    void MoveCurrentFilesToBackup(string installDir, string backupDir);

    /// <summary>Moves extracted files from <paramref name="extractDir"/> into <paramref name="installDir"/>.</summary>
    void CommitExtractedFiles(string extractDir, string installDir);

    /// <summary>Restores <paramref name="installDir"/> from <paramref name="backupDir"/> after a failed deployment.</summary>
    void RollbackFromBackup(string installDir, string backupDir);

    /// <summary>Copies the running installer executable into <paramref name="installDir"/> and returns its target path.</summary>
    string CopySelfInstaller(string installDir, string installerFileName);

    /// <summary>Deletes a directory if it exists, ignoring transient IO locks.</summary>
    void TryDeleteDirectory(string path);

    /// <summary>Deletes a file if it exists, ignoring transient IO locks.</summary>
    void TryDeleteFile(string path);
}
