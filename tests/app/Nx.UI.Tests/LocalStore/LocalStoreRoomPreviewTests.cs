// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>A stored room never previews a message that was recalled, changed, removed, cleared or has expired.</summary>
[Collection("Headless")]
public sealed class LocalStoreRoomPreviewTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";
    private const string Secret = "nội dung riêng";

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(s_t0);
    private readonly List<ILocalWorkspaceStore> _stores = [];

    private string DbPath => Path.Combine(_dir, "scope", "workspace.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ILocalWorkspaceStore store in _stores)
        {
            await store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    public static TheoryData<bool, string, bool> Withdrawals()
    {
        TheoryData<bool, string, bool> data = [];
        foreach (bool sqlite in new[] { false, true })
        {
            foreach (string what in new[] { "recalled", "edited", "hidden", "cleared" })
            {
                data.Add(sqlite, what, false);
                // The list came after the change was stored: one asked for before it still carries the text.
                data.Add(sqlite, what, true);
            }

            // A room never opened holds no message: only a push can tell of it.
            data.Add(sqlite, "recalled, never opened", false);
            data.Add(sqlite, "edited, never opened", false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Withdrawals))]
    public async Task LoadRooms_WithoutAServer_ShowsNoTextOfAWithdrawnMessage(bool sqlite, string what, bool listWrittenAfter)
    {
        ArgumentNullException.ThrowIfNull(what);
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.ReplaceRoomsAsync([Room()]).ConfigureAwait(true);
        if (!what.EndsWith("never opened", StringComparison.Ordinal))
        {
            await store.UpsertMessagesAsync(s_room, [Stored(Message(), modSeq: 2)]).ConfigureAwait(true);
        }

        switch (what.Split(',')[0])
        {
            case "recalled":
                _ = await store.UpsertPushedMessageAsync(s_room, Stored(Message() with { IsRecalled = true, Body = string.Empty }, modSeq: 3)).ConfigureAwait(true);
                break;
            case "edited":
                _ = await store.UpsertPushedMessageAsync(s_room, Stored(Message() with { IsEdited = true, Body = "đã sửa" }, modSeq: 3)).ConfigureAwait(true);
                break;
            case "hidden":
                await store.DeleteMessageAsync(s_room, s_message).ConfigureAwait(true);
                break;
            default:
                await store.ClearRoomMessagesAsync(s_room, 2).ConfigureAwait(true);
                break;
        }

        if (listWrittenAfter)
        {
            await store.ReplaceRoomsAsync([Room()]).ConfigureAwait(true);
        }

        ConversationRoomItem loaded = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Equal((string.Empty, string.Empty, Guid.Empty), (loaded.LastMessagePreview, loaded.LastMessageSenderPrefix, loaded.LastMessageSenderId));
        Assert.Equal((2L, s_t0), (loaded.LastMessageSeq, loaded.LastActivityAtUtc));
        await this.AssertNotOnDiskAsync(sqlite).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadRooms_AfterTheMessageExpired_HasDroppedItsPreview(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.ReplaceRoomsAsync([Room() with { LastMessageExpiresAtUtc = s_t0.AddMinutes(1) }]).ConfigureAwait(true);
        Assert.Equal(Secret, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).LastMessagePreview);

        _time.Advance(TimeSpan.FromMinutes(1));

        ConversationRoomItem loaded = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Equal((string.Empty, s_t0), (loaded.LastMessagePreview, loaded.LastActivityAtUtc));
        await this.AssertNotOnDiskAsync(sqlite).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadRooms_WhenTheStoredMessageStillSaysWhatTheRowSays_KeepsThePreview(bool sqlite)
    {
        ILocalWorkspaceStore store = await this.OpenAsync(sqlite).ConfigureAwait(true);
        await store.ReplaceRoomsAsync([Room()]).ConfigureAwait(true);

        // Listed after its edit, then synced with a reaction; and an older message of the room removed.
        await store.UpsertMessagesAsync(s_room, [Stored(Message() with { IsEdited = true }, modSeq: 4)]).ConfigureAwait(true);
        Guid older = Guid.CreateVersion7();
        await store.UpsertMessagesAsync(s_room, [Stored(Message() with { MessageId = older, RoomSeq = 1 }, modSeq: 1)]).ConfigureAwait(true);
        await store.DeleteMessageAsync(s_room, older).ConfigureAwait(true);

        Assert.Equal(Secret, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).LastMessagePreview);
    }

    private async Task AssertNotOnDiskAsync(bool sqlite)
    {
        if (!sqlite)
        {
            return;
        }

        using SqliteConnection raw = new($"Data Source={this.DbPath};Mode=ReadOnly;Pooling=False");
        await raw.OpenAsync().ConfigureAwait(true);
        using SqliteCommand cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT payload FROM rooms";
        string payload = (string)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!;
        // The serializer escapes non-ASCII letters, so the row is read back before it is searched.
        Assert.DoesNotContain(Secret, System.Text.RegularExpressions.Regex.Unescape(payload), StringComparison.Ordinal);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "DisposeAsync disposes every store.")]
    private async Task<ILocalWorkspaceStore> OpenAsync(bool sqlite)
    {
        ILocalWorkspaceStore store = sqlite
            ? await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath, _time).ConfigureAwait(true)
            : new InMemoryLocalWorkspaceStore(ScopeKey, _time);
        _stores.Add(store);
        return store;
    }

    private static ConversationRoomItem Room() => new()
    {
        RoomId = s_room,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "kênh",
        LastSeq = 2,
        LastMessageSeq = 2,
        LastMessageSenderId = Guid.Parse("01930000-0000-7000-8000-00000000d003"),
        LastMessageSenderPrefix = "Đồng nghiệp: ",
        LastMessagePreview = Secret,
        LastActivityAtUtc = s_t0,
    };

    private static ChatMessageItem Message() => new()
    {
        MessageId = s_message,
        RoomId = s_room,
        RoomSeq = 2,
        SenderId = Guid.Parse("01930000-0000-7000-8000-00000000d003"),
        SenderName = "Đồng nghiệp",
        Body = Secret,
        CreatedAtUtc = s_t0,
    };

    private static StoredMessage Stored(ChatMessageItem message, long modSeq) => new(message, modSeq, 0);
}
