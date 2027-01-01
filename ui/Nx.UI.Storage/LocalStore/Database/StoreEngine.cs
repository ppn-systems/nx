// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nalix.Database;
using Nalix.Database.Abstractions.Exceptions;
using Nalix.Database.Abstractions.Storage;
using Nalix.Database.Options;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>The settings a store is built with, and what its errors mean.</summary>
internal static class StoreEngine
{
    // 16 MB and 128 rows a page: the memory the message pages may take, and a page small enough that reading a screen
    // of messages loads little else. With 8 MB and the default 1,024 rows a screen took 25 times as long.
    private const long TieredBudgetBytes = 16L * 1024 * 1024;
    private const int RowsPerPage = 128;

    // A log segment is replayed at a start after a kill, and stays on disk until a checkpoint.
    private const long WalSegmentBytes = 8L * 1024 * 1024;

    /// <summary>Opens or creates the store of <paramref name="folder"/>.</summary>
    public static StoreSource Build(string folder, byte[]? key, LocalStoreSettings settings)
    {
        IStorageDevice? device = settings.Device?.Invoke(folder);
        try
        {
            return new StoreSource(Builder(folder, device, key, settings).Build(), device);
        }
        catch
        {
            device?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Makes an empty store that lives in memory only: no folder, no log, no key. Its message pages are never evicted, so
    /// the engine writes no swap file either.
    /// </summary>
    public static StoreSource BuildInMemory(LocalStoreSettings settings)
        => new(Builder(null, null, null, settings).Build(), null);

    /// <summary>
    /// Reads what can still be read of <paramref name="folder"/>, writing nothing. Only for a folder that was set aside.
    /// </summary>
    public static DatabaseRescueResult OpenRescue(string folder, byte[]? key, LocalStoreSettings settings)
        => Builder(folder, null, key, settings).OpenRescue();

    private static DatabaseDataSourceBuilder Builder(string? folder, IStorageDevice? device, byte[]? key, LocalStoreSettings settings)
    {
        DatabaseDataSourceBuilder builder = new DatabaseDataSourceBuilder()
            .Configure(options =>
            {
                // Zero: nothing is evicted.
                options.TieredMemoryBudgetBytes = folder is null ? 0 : TieredBudgetBytes;
                options.PageSlotCapacity = RowsPerPage;

                // Reading every page at a start is what the tiered table is there to avoid; damage shows at a read.
                options.VerifyTieredPagesOnOpen = false;
                options.MaxWalSegmentBytes = WalSegmentBytes;

                // An acknowledged write survives a kill.
                options.SyncMode = folder is null ? WalSyncMode.Disabled : WalSyncMode.FlushPerCommit;

                // The store decides itself when a checkpoint is worth its time.
                options.CheckpointOnDispose = false;
                options.CompressSnapshots = settings.CompressSnapshots;
            })
            .UseSchemaVersion(1)
            .EnableAutomaticSchemaUpgrade();
        builder = folder is null ? builder.UseVolatileMemory()
            : device is null ? builder.UseDirectory(folder)
            : builder.UseStorageDevice(device);
        if (key is not null)
        {
            builder = builder.UseEncryption(key);
        }

        _ = builder.RegisterTable<Guid, RoomRow>();
        _ = builder.RegisterTable<Guid, MessageRow>();
        _ = builder.RegisterTable<Guid, MemberListRow>();
        _ = builder.RegisterTable<Guid, LabelRow>();
        _ = builder.RegisterTable<Guid, DraftRow>();
        _ = builder.RegisterTable<Guid, KeptRow>();
        _ = builder.RegisterTable<Guid, SavedPathRow>();
        _ = builder.RegisterTable<Guid, CursorRow>();
        _ = builder.RegisterTable<Guid, MemberNameRow>();
        _ = builder.RegisterTable<Guid, MarkRow>();
        return builder;
    }

    /// <summary>
    /// Whether the files themselves are bad. A wrong key counts: a store is opened only with a key that was read
    /// properly. A newer format, a missing key, a full disk and a busy file do not.
    /// </summary>
    public static bool IsDamage(Exception error) => error switch
    {
        DatabaseCorruptionException => true,
        DatabaseEncryptionException encryption => encryption.ErrorCode is DatabaseEncryptionErrorCode.CorruptedVault
            or DatabaseEncryptionErrorCode.CorruptedFileHeader or DatabaseEncryptionErrorCode.AuthenticationFailed
            or DatabaseEncryptionErrorCode.InvalidKey,
        _ => false,
    };

    /// <summary>Whether another attempt a moment later may pass: a busy folder, or one that may not be used now.</summary>
    public static bool IsBusy(Exception error) => error is UnauthorizedAccessException || (error is IOException io && !IsDiskFull(io));

    private static bool IsDiskFull(IOException error) => OperatingSystem.IsWindows()
        ? (error.HResult & 0xFFFF) is 0x27 or 0x70
        : error.HResult == 28;
}

/// <summary>An open engine and the device under it, when the device is not the engine's own.</summary>
internal sealed record StoreSource(DatabaseDataSource Data, IStorageDevice? Device) : IDisposable
{
    public void Dispose()
    {
        this.Data.Dispose();
        this.Device?.Dispose();
    }
}
