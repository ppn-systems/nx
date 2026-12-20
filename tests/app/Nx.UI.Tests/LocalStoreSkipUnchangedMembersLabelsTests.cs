// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.Contracts.Chat;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests;

[Collection("Headless")]
public sealed class LocalStoreSkipUnchangedMembersLabelsTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private SqliteLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public async Task InitializeAsync()
    {
        this._store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadWrite;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        Exec(raw, "CREATE TABLE IF NOT EXISTS write_log(t TEXT)");
        foreach (string table in new[] { "members", "labels" })
        {
            Exec(raw, $"CREATE TRIGGER log_ins_{table} AFTER INSERT ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
            Exec(raw, $"CREATE TRIGGER log_upd_{table} AFTER UPDATE ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
            Exec(raw, $"CREATE TRIGGER log_del_{table} AFTER DELETE ON {table} BEGIN INSERT INTO write_log VALUES('{table}'); END");
        }
    }

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task ReplaceMembers_IdenticalRepeat_WritesNothing()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        List<ConversationMemberItem> members = [Member("a"), Member("b"), Member("c")];
        await store.ReplaceMembersAsync(room, members).ConfigureAwait(true);
        long baseline = this.LogCount();
        Assert.Equal(3L, baseline);

        await store.ReplaceMembersAsync(room, [.. members.Select(m => m with { })]).ConfigureAwait(true);

        Assert.Equal(baseline, this.LogCount());
    }

    [Fact]
    public async Task ReplaceMembers_OneMemberChanged_WritesExactlyOneRow()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        List<ConversationMemberItem> members = [Member("a"), Member("b"), Member("c")];
        await store.ReplaceMembersAsync(room, members).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceMembersAsync(room, [members[0], members[1] with { DisplayName = "b2" }, members[2]]).ConfigureAwait(true);

        Assert.Equal(baseline + 1, this.LogCount());
        IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
        Assert.Equal(["a", "b2", "c"], [.. loaded.Select(m => m.DisplayName)]);
    }

    [Fact]
    public async Task ReplaceMembers_Reordered_WritesOnlyMovedRowsAndLoadsInNewOrder()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        List<ConversationMemberItem> members = [Member("a"), Member("b"), Member("c")];
        await store.ReplaceMembersAsync(room, members).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceMembersAsync(room, [members[1], members[0], members[2]]).ConfigureAwait(true);

        Assert.Equal(baseline + 2, this.LogCount());
        IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
        Assert.Equal(["b", "a", "c"], [.. loaded.Select(m => m.DisplayName)]);
    }

    [Fact]
    public async Task ReplaceMembers_RemovedMember_DeletesOnlyThatRow()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        List<ConversationMemberItem> members = [Member("a"), Member("b"), Member("c")];
        await store.ReplaceMembersAsync(room, members).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceMembersAsync(room, [members[0], members[1]]).ConfigureAwait(true);

        Assert.Equal(baseline + 1, this.LogCount());
        IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
        Assert.Equal(["a", "b"], [.. loaded.Select(m => m.DisplayName)]);
    }

    [Fact]
    public async Task ReplaceMembers_EmptyList_ClearsRoom_AndOtherRoomUntouched()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room1 = Guid.NewGuid();
        Guid room2 = Guid.NewGuid();
        await store.ReplaceMembersAsync(room1, [Member("a"), Member("b")]).ConfigureAwait(true);
        await store.ReplaceMembersAsync(room2, [Member("z")]).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceMembersAsync(room1, []).ConfigureAwait(true);

        Assert.Equal(baseline + 2, this.LogCount());
        Assert.Empty(await store.LoadMembersAsync(room1).ConfigureAwait(true));
        IReadOnlyList<ConversationMemberItem> other = await store.LoadMembersAsync(room2).ConfigureAwait(true);
        _ = Assert.Single(other);
        Assert.Equal("z", other[0].DisplayName);
    }

    [Fact]
    public async Task ReplaceMembers_StripsAvatarBytes_AndRoundTripsFields()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ConversationMemberItem input = Member("a") with
        {
            AvatarBytes = [1, 2, 3],
            Role = RoomMemberRole.Owner,
            RoleLabel = "Chủ phòng",
            IsOnline = true,
            AvatarColorIndex = 4,
            AvatarObjectId = Guid.NewGuid(),
        };

        await store.ReplaceMembersAsync(room, [input]).ConfigureAwait(true);

        IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
        ConversationMemberItem item = Assert.Single(loaded);
        Assert.Equal(input with { AvatarBytes = null }, item);
        Assert.Null(item.AvatarBytes);
    }

    [Fact]
    public async Task ReplaceLabels_IdenticalRepeat_WritesNothing()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        List<ConversationLabelItem> labels = [Label("a"), Label("b"), Label("c")];
        await store.ReplaceLabelsAsync(labels).ConfigureAwait(true);
        long baseline = this.LogCount();
        Assert.Equal(3L, baseline);

        await store.ReplaceLabelsAsync([.. labels.Select(l => l with { })]).ConfigureAwait(true);

        Assert.Equal(baseline, this.LogCount());
    }

    [Fact]
    public async Task ReplaceLabels_OneChanged_WritesExactlyOneRow()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        List<ConversationLabelItem> labels = [Label("a"), Label("b"), Label("c")];
        await store.ReplaceLabelsAsync(labels).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceLabelsAsync([labels[0], labels[1] with { Name = "b2" }, labels[2]]).ConfigureAwait(true);

        Assert.Equal(baseline + 1, this.LogCount());
        IReadOnlyList<ConversationLabelItem> loaded = await store.LoadLabelsAsync().ConfigureAwait(true);
        Assert.Equal(["a", "b2", "c"], [.. loaded.Select(l => l.Name)]);
    }

    [Fact]
    public async Task ReplaceLabels_RemovedLabel_DeletesOnlyThatRow()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        List<ConversationLabelItem> labels = [Label("a"), Label("b"), Label("c")];
        await store.ReplaceLabelsAsync(labels).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceLabelsAsync([labels[0], labels[1]]).ConfigureAwait(true);

        Assert.Equal(baseline + 1, this.LogCount());
        IReadOnlyList<ConversationLabelItem> loaded = await store.LoadLabelsAsync().ConfigureAwait(true);
        Assert.Equal(["a", "b"], [.. loaded.Select(l => l.Name)]);
    }

    [Fact]
    public async Task ReplaceLabels_Reordered_WritesOnlyMovedRowsAndLoadsInNewOrder()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        List<ConversationLabelItem> labels = [Label("a"), Label("b"), Label("c")];
        await store.ReplaceLabelsAsync(labels).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceLabelsAsync([labels[1], labels[0], labels[2]]).ConfigureAwait(true);

        Assert.Equal(baseline + 2, this.LogCount());
        IReadOnlyList<ConversationLabelItem> loaded = await store.LoadLabelsAsync().ConfigureAwait(true);
        Assert.Equal(["b", "a", "c"], [.. loaded.Select(l => l.Name)]);
    }

    [Fact]
    public async Task ReplaceMembers_DuplicateIds_Sqlite_LastOccurrenceWinsAndSortsAtItsPosition()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ConversationMemberItem a1 = Member("a1");

        await store.ReplaceMembersAsync(room, [a1, Member("b"), a1 with { DisplayName = "a2" }]).ConfigureAwait(true);

        IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
        Assert.Equal(["b", "a2"], [.. loaded.Select(m => m.DisplayName)]);
    }

    [Fact]
    public async Task ReplaceMembers_DuplicateIds_ThenRepeat_RewritesTheFlippedRowTwice_ObservedBehaviour()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        Guid room = Guid.NewGuid();
        ConversationMemberItem a1 = Member("a1");
        ConversationMemberItem b = Member("b");
        ConversationMemberItem a2 = a1 with { DisplayName = "a2" };
        await store.ReplaceMembersAsync(room, [a1, b, a2]).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceMembersAsync(room, [a1, b, a2]).ConfigureAwait(true);

        // Observed: within one call the first occurrence flips the stored row back to its payload and the last occurrence
        // flips it again, so a repeat is NOT a no-op for duplicate ids (two writes, same final state). Characterisation only.
        Assert.Equal(baseline + 2, this.LogCount());
    }

    /// <summary>Characterises a known divergence between the stores (the in-memory one keeps duplicates); not a requirement.</summary>
    [Fact]
    public async Task ReplaceMembers_DuplicateIds_Memory_KeepsAllEntriesVerbatim_KnownDivergenceFromSqlite()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        await using (store.ConfigureAwait(true))
        {
            Guid room = Guid.NewGuid();
            ConversationMemberItem a1 = Member("a1");

            await store.ReplaceMembersAsync(room, [a1, Member("b"), a1 with { DisplayName = "a2" }]).ConfigureAwait(true);

            IReadOnlyList<ConversationMemberItem> loaded = await store.LoadMembersAsync(room).ConfigureAwait(true);
            Assert.Equal(["a1", "b", "a2"], [.. loaded.Select(m => m.DisplayName)]);
        }
    }

    [Fact]
    public async Task ReplaceLabels_DuplicateIds_Sqlite_LastOccurrenceWinsAndSortsAtItsPosition()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        ConversationLabelItem a1 = Label("a1");

        await store.ReplaceLabelsAsync([a1, Label("b"), a1 with { Name = "a2" }]).ConfigureAwait(true);

        IReadOnlyList<ConversationLabelItem> loaded = await store.LoadLabelsAsync().ConfigureAwait(true);
        Assert.Equal(["b", "a2"], [.. loaded.Select(l => l.Name)]);
    }

    [Fact]
    public async Task ReplaceLabels_DuplicateIds_ThenRepeat_RewritesTheFlippedRowTwice_ObservedBehaviour()
    {
        SqliteLocalWorkspaceStore store = this._store!;
        ConversationLabelItem a1 = Label("a1");
        ConversationLabelItem b = Label("b");
        ConversationLabelItem a2 = a1 with { Name = "a2" };
        await store.ReplaceLabelsAsync([a1, b, a2]).ConfigureAwait(true);
        long baseline = this.LogCount();

        await store.ReplaceLabelsAsync([a1, b, a2]).ConfigureAwait(true);

        // Observed: within one call the first occurrence flips the stored row back to its payload and the last occurrence
        // flips it again, so a repeat is NOT a no-op for duplicate ids (two writes, same final state). Characterisation only.
        Assert.Equal(baseline + 2, this.LogCount());
    }

    /// <summary>Characterises a known divergence between the stores (the in-memory one keeps duplicates); not a requirement.</summary>
    [Fact]
    public async Task ReplaceLabels_DuplicateIds_Memory_KeepsAllEntriesVerbatim_KnownDivergenceFromSqlite()
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        await using (store.ConfigureAwait(true))
        {
            ConversationLabelItem a1 = Label("a1");

            await store.ReplaceLabelsAsync([a1, Label("b"), a1 with { Name = "a2" }]).ConfigureAwait(true);

            IReadOnlyList<ConversationLabelItem> loaded = await store.LoadLabelsAsync().ConfigureAwait(true);
            Assert.Equal(["a1", "b", "a2"], [.. loaded.Select(l => l.Name)]);
        }
    }

    private static ConversationMemberItem Member(string name) => new()
    {
        MemberId = Guid.NewGuid(),
        DisplayName = name,
    };

    private static ConversationLabelItem Label(string name) => new()
    {
        LabelId = Guid.NewGuid(),
        Name = name,
    };

    private static void Exec(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private long LogCount()
    {
        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM write_log";
        return (long)cmd.ExecuteScalar()!;
    }
}
