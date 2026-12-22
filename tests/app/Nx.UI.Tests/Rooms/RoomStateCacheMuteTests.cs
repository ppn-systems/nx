// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Rooms;

public sealed class RoomStateCacheMuteTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private static ConversationRoomItem Room(Guid id, WorkspaceSection section = WorkspaceSection.InternalChat) => new()
    {
        RoomId = id,
        Section = section,
        Kind = ConversationKind.PublicChannel,
        Title = "phong",
        UnreadCount = 3,
        LastSeq = 9,
        LastMessagePreview = "xin chao",
    };

    /// <summary>The cache is internal to the view-model assembly; tests reach it through its public store interface plus reflection for seeding.</summary>
    private sealed class CacheHandle
    {
        private static readonly Type s_type = typeof(WorkspaceViewModel).Assembly.GetType("Nx.UI.ViewModels.Workspace.RoomStateCache", throwOnError: true)!;
        private readonly object _cache = Activator.CreateInstance(s_type, nonPublic: true)!;

        public CacheHandle(ConversationRoomItem[] rooms)
            => _ = s_type.GetMethod("ReplaceMetadata")!.Invoke(_cache, [rooms, new List<QuickReplyTemplate>()]);

        public IReadOnlyList<ConversationRoomItem> Rooms => (IReadOnlyList<ConversationRoomItem>)s_type.GetProperty("Rooms")!.GetValue(_cache)!;

        public ConversationRoomItem? FindRoom(Guid id) => this.Rooms.FirstOrDefault(r => r.RoomId == id);

        public bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh) => ((IRoomMuteStore)_cache).ApplyPreferences(fresh);

        public bool ExpireMutes(DateTimeOffset now) => ((IRoomMuteStore)_cache).ExpireMutes(now);

        public DateTimeOffset? NextMuteExpiry(DateTimeOffset now) => ((IRoomMuteStore)_cache).NextMuteExpiry(now);
    }

    private static CacheHandle Cache(params ConversationRoomItem[] rooms) => new(rooms);

    [Fact]
    public void ApplyPreferences_ChangedLevelMutePinHide_UpdatesOnlyThoseFieldsAndReturnsTrue()
    {
        Guid id = Guid.NewGuid();
        CacheHandle cache = Cache(Room(id));
        DateTimeOffset until = s_now.AddHours(1);

        bool changed = cache.ApplyPreferences([Room(id) with { IsPinned = true, IsMuted = true, MutedUntilUtc = until, NotifyLevel = NotifyLevel.None, IsHidden = true, Title = "doi ten" }]);

        Assert.True(changed);
        ConversationRoomItem room = Assert.Single(cache.Rooms);
        Assert.True(room.IsPinned);
        Assert.True(room.IsMuted);
        Assert.Equal(until, room.MutedUntilUtc);
        Assert.Equal(NotifyLevel.None, room.NotifyLevel);
        Assert.True(room.IsHidden);
        Assert.Equal("phong", room.Title);
    }

    [Fact]
    public void ApplyPreferences_KeepsUnreadLastSeqAndPreview()
    {
        Guid id = Guid.NewGuid();
        CacheHandle cache = Cache(Room(id));

        _ = cache.ApplyPreferences([Room(id) with { IsPinned = true, UnreadCount = 0, LastSeq = 1, LastMessagePreview = "cu" }]);

        ConversationRoomItem room = Assert.Single(cache.Rooms);
        Assert.Equal(3, room.UnreadCount);
        Assert.Equal(9, room.LastSeq);
        Assert.Equal("xin chao", room.LastMessagePreview);
    }

    [Fact]
    public void ApplyPreferences_IdenticalPreferences_ReturnsFalse()
    {
        Guid id = Guid.NewGuid();
        CacheHandle cache = Cache(Room(id));

        Assert.False(cache.ApplyPreferences([Room(id)]));
    }

    [Fact]
    public void ApplyPreferences_RoomMissingFromCacheOrFromFresh_IsLeftAlone()
    {
        Guid kept = Guid.NewGuid();
        CacheHandle cache = Cache(Room(kept) with { IsPinned = true });

        bool changed = cache.ApplyPreferences([Room(Guid.NewGuid()) with { IsPinned = true }]);

        Assert.False(changed);
        Assert.True(Assert.Single(cache.Rooms).IsPinned);
        Assert.Equal(kept, cache.Rooms[0].RoomId);
    }

    [Fact]
    public void ApplyPreferences_OmnichannelRoom_IsIgnored()
    {
        Guid id = Guid.NewGuid();
        CacheHandle cache = Cache(Room(id, WorkspaceSection.Omnichannel));

        bool changed = cache.ApplyPreferences([Room(id, WorkspaceSection.Omnichannel) with { IsPinned = true }]);

        Assert.False(changed);
        Assert.False(Assert.Single(cache.Rooms).IsPinned);
    }

    [Fact]
    public void ExpireMutes_ClearsOnlyExpiredTimedMutes()
    {
        Guid expired = Guid.NewGuid();
        Guid live = Guid.NewGuid();
        CacheHandle cache = Cache(
            Room(expired) with { IsMuted = true, MutedUntilUtc = s_now.AddMinutes(-1) },
            Room(live) with { IsMuted = true, MutedUntilUtc = s_now.AddMinutes(5) });

        Assert.True(cache.ExpireMutes(s_now));

        Assert.False(cache.FindRoom(expired)!.IsMuted);
        Assert.Equal(s_now.AddMinutes(-1), cache.FindRoom(expired)!.MutedUntilUtc);
        Assert.True(cache.FindRoom(live)!.IsMuted);
        Assert.False(cache.ExpireMutes(s_now));
    }

    [Fact]
    public void ExpireMutes_IndefiniteMute_IsKept()
    {
        Guid id = Guid.NewGuid();
        CacheHandle cache = Cache(Room(id) with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue });

        Assert.False(cache.ExpireMutes(s_now.AddDays(400)));
        Assert.True(cache.FindRoom(id)!.IsMuted);
    }

    [Fact]
    public void NextMuteExpiry_ReturnsEarliestTimedAndIgnoresIndefiniteAndUnmuted()
    {
        CacheHandle cache = Cache(
            Room(Guid.NewGuid()) with { IsMuted = true, MutedUntilUtc = s_now.AddHours(2) },
            Room(Guid.NewGuid()) with { IsMuted = true, MutedUntilUtc = s_now.AddHours(1) },
            Room(Guid.NewGuid()) with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue },
            Room(Guid.NewGuid()) with { IsMuted = false, MutedUntilUtc = s_now.AddMinutes(1) },
            Room(Guid.NewGuid()));

        Assert.Equal(s_now.AddHours(1), cache.NextMuteExpiry(s_now));
        Assert.Null(Cache(Room(Guid.NewGuid())).NextMuteExpiry(s_now));
    }
}
