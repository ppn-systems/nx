// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Storage;
using Nalix.Database.Storage;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>
/// The disk under a real store, which a test can fill. Full: a write larger than <see cref="RoomLeft"/> bytes fails as
/// on a disk with no room, while a small one still finds room. Refusing: every write fails.
/// </summary>
internal sealed class TestDisk
{
    public const int RoomLeft = 8_000;

    private volatile int _largest = int.MaxValue;

    public LocalStoreSettings Settings => this.SettingsAt(TimeProvider.System);

    public LocalStoreSettings SettingsAt(TimeProvider time)
        => new() { Time = time, Device = folder => new Device(this, new FileSystemStorageDevice(folder, restrictFilePermissions: true)) };

    public Task<DiskLocalWorkspaceStore> OpenAsync(string scopeKey, string folder, byte[]? key = null)
        => DiskLocalWorkspaceStore.OpenAsync(scopeKey, folder, key, mediaDirectory: null, this.Settings);

    /// <summary>The disk fills at once, whatever the store has queued.</summary>
    public void FillNow() => _largest = RoomLeft;

    public void RefuseNow() => _largest = -1;

    public void FreeNow() => _largest = int.MaxValue;

    // After what the store has queued.
    public Task FillAsync(DiskLocalWorkspaceStore store) => StoreProbe.QueuedAsync(store, this.FillNow);

    public Task RefuseAsync(DiskLocalWorkspaceStore store) => StoreProbe.QueuedAsync(store, this.RefuseNow);

    public Task FreeAsync(DiskLocalWorkspaceStore store) => StoreProbe.QueuedAsync(store, this.FreeNow);

    private static IOException NoRoom()
        => new("There is no room on the disk.", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);

    private sealed class Device(TestDisk disk, FileSystemStorageDevice inner) : IStorageDevice
    {
        public bool FileExists(string relativePath) => inner.FileExists(relativePath);

        public IReadOnlyList<string> ListFiles() => inner.ListFiles();

        public void DeleteFile(string relativePath) => inner.DeleteFile(relativePath);

        public void MoveFile(string sourceRelativePath, string destinationRelativePath, bool overwrite)
            => inner.MoveFile(sourceRelativePath, destinationRelativePath, overwrite);

        public IStorageFile OpenFile(string relativePath, bool writable, bool truncate = false)
            => new Capped(disk, inner.OpenFile(relativePath, writable, truncate));

        public void Dispose() => inner.Dispose();
    }

    private sealed class Capped(TestDisk disk, IStorageFile inner) : IStorageFile
    {
        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination) => inner.ReadAt(offset, destination);

        public void WriteAt(long offset, ReadOnlySpan<byte> source)
        {
            if (source.Length > disk._largest)
            {
                throw NoRoom();
            }

            inner.WriteAt(offset, source);
        }

        public void SetLength(long length) => inner.SetLength(length);

        public void Flush(bool flushToDisk) => inner.Flush(flushToDisk);

        public void Dispose() => inner.Dispose();
    }
}
