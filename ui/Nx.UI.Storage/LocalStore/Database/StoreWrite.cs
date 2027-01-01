// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Database;
using Nalix.Database.Abstractions.Schema;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>One transaction, counting what it writes for the checkpoint.</summary>
internal sealed class StoreWrite(DatabaseTransaction tx)
{
    public int Rows { get; private set; }

    /// <summary>Text the member no longer sees is leaving the store.</summary>
    public bool Removed { get; private set; }

    /// <summary>A person was erased: their name leaves the disk at once.</summary>
    public bool Erased { get; private set; }

    public TableSet<Guid, TRow> Table<TRow>()
        where TRow : struct, IKeyedTableRow<TRow, Guid>
        => tx.Table<Guid, TRow>();

    public void Put<TRow>(in TRow row)
        where TRow : struct, IKeyedTableRow<TRow, Guid>
    {
        tx.Upsert(in row);
        this.Rows++;
    }

    public bool Delete<TRow>(Guid key)
        where TRow : struct, IKeyedTableRow<TRow, Guid>
    {
        bool deleted = tx.Table<Guid, TRow>().Delete(key);
        this.Rows += deleted ? 1 : 0;
        return deleted;
    }

    public void NoteRemoval() => this.Removed = true;

    public void NoteErasure() => this.Erased = true;
}
