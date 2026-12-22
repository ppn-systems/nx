// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Versioned DDL of the per-scope workspace database.</summary>
internal static class LocalStoreSchema
{
    public const int CurrentVersion = 3;

    public const string V1 = """
        CREATE TABLE rooms(room_id TEXT PRIMARY KEY, sort_key INTEGER NOT NULL, payload TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE messages(message_id TEXT PRIMARY KEY, room_id TEXT NOT NULL, room_seq INTEGER NOT NULL, mod_seq INTEGER NOT NULL, expires_at_unix_ms INTEGER NOT NULL, payload TEXT NOT NULL) WITHOUT ROWID;
        CREATE INDEX ix_messages_room_seq ON messages(room_id, room_seq);
        CREATE TABLE members(room_id TEXT NOT NULL, member_id TEXT NOT NULL, ordinal INTEGER NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(room_id, member_id)) WITHOUT ROWID;
        CREATE TABLE labels(label_id TEXT PRIMARY KEY, ordinal INTEGER NOT NULL, payload TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE drafts(room_id TEXT PRIMARY KEY, payload TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE saved_attachments(message_id TEXT PRIMARY KEY, local_path TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE room_sync_state(room_id TEXT PRIMARY KEY, highest_mod_seq INTEGER NOT NULL) WITHOUT ROWID;
        CREATE TABLE kv(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
        """;

    public const string V2 = "CREATE INDEX ix_messages_expiry ON messages(expires_at_unix_ms) WHERE expires_at_unix_ms > 0;";

    /// <summary>The room of a saved path, filled in when the message row that says it is about to be replaced.</summary>
    public const string V3 = "ALTER TABLE saved_attachments ADD COLUMN room_id TEXT;";

    /// <summary>
    /// <c>Steps[i]</c> is the DDL that brings a database from version <c>i</c> to <c>i + 1</c>.
    /// To add schema version N: append the DDL (no <c>CREATE</c> of existing tables) to <see cref="Steps"/>,
    /// raise <see cref="CurrentVersion"/> to N, and add a migration test that starts from the previous version's DDL.
    /// </summary>
    internal static readonly IReadOnlyList<string> Steps = [V1, V2, V3];
}
