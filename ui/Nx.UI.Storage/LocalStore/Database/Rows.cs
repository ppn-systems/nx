// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Database.Abstractions.Attributes;

namespace Nx.UI.Storage.LocalStore.Database;

// The tables of a store, one Guid key each. A payload is the JSON of LocalStoreJsonContext; a column beside it is there
// only for what is searched. An index column never holds one value in many rows: a row with nothing to be found by
// holds its own id (or, for an end, long.MaxValue), which no search asks for.

[Table("rooms")]
internal partial struct RoomRow
{
    [Key] public Guid Id;
    public byte[] Payload;
}

// Tiered: the one table that grows with use, so only its pages in use stay in memory.
[Table("messages", EvictionPolicy = TableEvictionPolicy.Tiered)]
[Index(nameof(RoomId), nameof(Order), IsOrdered = true)]
internal partial struct MessageRow
{
    [Key] public Guid Id;
    public Guid RoomId;

    // The room sequence, negated: an index is read upward only, and the newest message is read first.
    public long Order;

    [Index(IsOrdered = true)] public long Expiry;
    [Index] public Guid ObjectId;
    public long ModSeq;
    public byte[] Payload;
}

// One row a room, holding its whole member list.
[Table("members")]
internal partial struct MemberListRow
{
    [Key] public Guid Id;
    public byte[] Payload;
}

[Table("labels")]
internal partial struct LabelRow
{
    [Key] public Guid Id;
    public int Ordinal;
    public byte[] Payload;
}

[Table("drafts")]
internal partial struct DraftRow
{
    [Key] public Guid Id;
    public byte[] Payload;
}

[Table("kept", EvictionPolicy = TableEvictionPolicy.Tiered)]
internal partial struct KeptRow
{
    [Key] public Guid Id;
    [Index] public Guid RoomId;
    public byte[] Payload;
}

// Keyed by the message id. RoomId is filled in when the message row that says it is about to go.
[Table("saved_paths")]
internal partial struct SavedPathRow
{
    [Key] public Guid Id;
    [Index] public Guid RoomId;
    public string Path;
}

[Table("cursors")]
internal partial struct CursorRow
{
    [Key] public Guid Id;
    public long ModSeq;
}

[Table("member_names")]
internal partial struct MemberNameRow
{
    [Key] public Guid Id;
    public string Name;
    public bool Erased;
}

[Table("marks")]
internal partial struct MarkRow
{
    [Key] public Guid Id;
    public long AtUnixMs;
}
