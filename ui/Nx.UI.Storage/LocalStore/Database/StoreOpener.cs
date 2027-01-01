// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database;
using Nalix.Database.Abstractions.Exceptions;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// Opens a store folder. A busy or forbidden folder is tried again; a damaged one is set aside and replaced, with the
/// drafts, kept messages and saved paths that can still be read. Every other failure moves and deletes nothing.
/// </summary>
/// <remarks>
/// While <c>&lt;folder&gt;.damaged</c> exists, the store beside it has never been given to anyone: the rescue into it is
/// done again from the start by the next opening.
/// </remarks>
internal static class StoreOpener
{
    private static readonly TimeSpan s_busyPause = TimeSpan.FromMilliseconds(250);

    public const string DamagedSuffix = ".damaged";
    public const string DamageMarkSuffix = ".damage-found";

    // A set-aside store that could not be read: only the newest is kept.
    public const string UnreadableSuffix = ".unreadable";

    // A set-aside store that was read out and only waits to be deleted.
    private const string RescuedSuffix = ".rescued";

    public static async Task<StoreSource> OpenAsync(string folder, byte[]? key, LocalStoreSettings settings, CancellationToken ct)
    {
        bool setAside = false;
        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            StoreSource? source = null;
            try
            {
                if (!setAside && File.Exists(folder + DamageMarkSuffix) && Directory.Exists(folder))
                {
                    SetAside(folder);
                    setAside = true;
                }

                source = StoreEngine.Build(folder, key, settings);
                if (Directory.Exists(folder + DamagedSuffix))
                {
                    Rescue(folder + DamagedSuffix, source, key, settings);
                }

                File.Delete(folder + DamageMarkSuffix);
                DeleteFolder(folder + RescuedSuffix);
                return source;
            }
            catch (Exception ex) when (!setAside && StoreEngine.IsDamage(ex))
            {
                source?.Dispose();
                SetAside(folder);
                setAside = true;
            }
            catch (Exception ex) when (StoreEngine.IsBusy(ex) && attempt < settings.BusyAttempts)
            {
                source?.Dispose();
                await Task.Delay(s_busyPause, ct).ConfigureAwait(false);
            }
            catch
            {
                source?.Dispose();
                throw;
            }
        }
    }

    // A folder that cannot be renamed ends the opening: nothing else is done with it.
    private static void SetAside(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        CloseAbandonedFiles();
        try
        {
            if (Directory.Exists(folder + DamagedSuffix))
            {
                // A rescue was under way: this folder is its unfinished copy.
                Directory.Delete(folder, recursive: true);
            }
            else
            {
                Directory.Move(folder, folder + DamagedSuffix);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("The damaged store could not be set aside.", ex);
        }
    }

    // An engine that refuses a damaged store while opening it leaves files of the folder open, and Windows does not rename
    // a folder with an open file. Nothing refers to them any more: their finalizers close them.
    private static void CloseAbandonedFiles()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    // A failure to write into the new store is thrown, and the set-aside folder waits for the next opening.
    private static void Rescue(string damaged, StoreSource into, byte[]? key, LocalStoreSettings settings)
    {
        string folder = damaged[..^DamagedSuffix.Length];
        List<DraftRow> drafts = [];
        List<KeptRow> kept = [];
        List<SavedPathRow> paths = [];
        bool whole = true;
        try
        {
            using DatabaseRescueResult rescue = StoreEngine.OpenRescue(damaged, key, settings);
            whole &= CarriedEverything(rescue.Report);
            whole &= TryRead(rescue.DataSource, drafts);
            whole &= TryRead(rescue.DataSource, kept);
            whole &= TryRead(rescue.DataSource, paths);
        }
        catch (DatabaseException)
        {
            whole = false;
            CloseAbandonedFiles();
        }

        _ = into.Data.ExecuteTransaction(tx =>
        {
            foreach (DraftRow row in drafts)
            {
                tx.Upsert(in row);
            }

            foreach (KeptRow row in kept)
            {
                tx.Upsert(in row);
            }

            foreach (SavedPathRow row in paths)
            {
                tx.Upsert(in row);
            }
        });

        string next = folder + (whole ? RescuedSuffix : UnreadableSuffix);
        DeleteFolder(next);
        Directory.Move(damaged, next);
        if (whole)
        {
            DeleteFolder(next);
        }
    }

    // The rescue skips what it cannot read without an error; it keeps the intact rows behind a damaged page, of an
    // encrypted image too. After damage, the three tables carried over are whole only when the report counts every row
    // of each.
    private static bool CarriedEverything(DatabaseRescueReport report)
        => report.IsComplete
            || (report.Damages.All(static d => d.Kind == DatabaseRescueDamageKind.Snapshot)
                && report.Tables.Count(static t => t.TableName is "drafts" or "kept" or "saved_paths"
                    && t.SnapshotRowsExpected is not null && t.SnapshotRowsLoaded == t.SnapshotRowsExpected) == 3);

    private static bool TryRead(DatabaseDataSource source, List<DraftRow> into)
        => TryRead(() => source.Read(s =>
        {
            foreach (DraftRow row in s.Scan<DraftRow>())
            {
                into.Add(row);
            }
        }));

    private static bool TryRead(DatabaseDataSource source, List<KeptRow> into)
        => TryRead(() => source.Read(s =>
        {
            foreach (KeptRow row in s.Scan<KeptRow>())
            {
                into.Add(row);
            }
        }));

    private static bool TryRead(DatabaseDataSource source, List<SavedPathRow> into)
        => TryRead(() => source.Read(s =>
        {
            foreach (SavedPathRow row in s.Scan<SavedPathRow>())
            {
                into.Add(row);
            }
        }));

    private static bool TryRead(Action read)
    {
        try
        {
            read();
            return true;
        }
        catch (DatabaseException)
        {
            return false;
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next opening tries again.
        }
    }
}
