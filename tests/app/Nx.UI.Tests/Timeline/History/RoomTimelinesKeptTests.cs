// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline.History;

/// <summary>The link between the timelines and the messages only this device holds.</summary>
public sealed class RoomTimelinesKeptTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f701");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000f702");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ForgottenTimeline_GetsItsKeptRowsBack()
    {
        Handle handle = new();
        handle.Load(s_room, Msg(1));
        Guid kept = handle.Keep(s_room);

        handle.Forget(s_room);

        Assert.False(handle.HasLoaded(s_room));
        Assert.Equal([kept], handle.Rows(s_room).Select(static m => m.MessageId));
    }

    [Fact]
    public void ClearedTimelines_GetTheirKeptRowsBack_AndTheOpenRoomHoldsItsRowsOnce()
    {
        Handle handle = new();
        ChatMessageItem loaded = Msg(1);
        handle.Load(s_room, loaded);
        handle.Load(s_other, Msg(2));
        Guid inOpen = handle.Keep(s_room);
        Guid inOther = handle.Keep(s_other);

        handle.Clear(s_room);

        Assert.Equal([loaded.MessageId, inOpen], handle.Rows(s_room).Select(static m => m.MessageId));
        Assert.Equal([inOther], handle.Rows(s_other).Select(static m => m.MessageId));
    }

    [Fact]
    public void ReloadThatBringsTheServersCopy_EndsTheKeptMessage_AndShowsItOnce()
    {
        Handle handle = new();
        ChatMessageItem first = Msg(1);
        handle.Load(s_room, first);
        Guid kept = handle.Keep(s_room);
        ChatMessageItem served = Msg(2) with { IsMine = true, ClientMessageId = kept };

        handle.Reload(s_room, [first, served]);

        Assert.False(handle.IsKept(kept));
        Assert.Equal([first.MessageId, served.MessageId], handle.Rows(s_room).Select(static m => m.MessageId));
        Assert.Equal([kept], handle.Released);
    }

    [Fact]
    public void ExpiredKeptMessage_LeavesTheRowsAndIsReleased()
    {
        Handle handle = new();
        ChatMessageItem first = Msg(1);
        handle.Load(s_room, first);
        Guid kept = handle.Keep(s_room, disappearingSeconds: 60);
        handle.Time.Advance(TimeSpan.FromSeconds(61));

        Assert.False(handle.TryBeginSendAgain(kept));

        Assert.False(handle.IsKept(kept));
        Assert.Equal([first.MessageId], handle.Rows(s_room).Select(static m => m.MessageId));
        Assert.Equal([kept], handle.Released);
    }

    private static ChatMessageItem Msg(long seq)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = Guid.Empty,
            SenderName = "Khách",
            Body = "m" + seq,
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_now,
        };

    /// <summary>The parts are internal to the view-model assembly, so tests reach them by reflection.</summary>
    private sealed class Handle
    {
        private static readonly Type s_keptType = TypeOf("KeptMessages");
        private static readonly Type s_timelinesType = TypeOf("RoomTimelines");
        private readonly object _kept = Activator.CreateInstance(s_keptType, nonPublic: true)!;
        private readonly object _timelines;

        public Handle()
        {
            _timelines = Activator.CreateInstance(s_timelinesType, [_kept])!;
            _ = s_keptType.GetProperty("Time")!.GetSetMethod()!.Invoke(_kept, [this.Time]);
            Action<KeptMessage> released = entry => this.Released.Add(entry.Message.ClientMessageId);
            s_keptType.GetEvent("Released")!.AddEventHandler(_kept, released);
        }

        public FakeTimeProvider Time { get; } = new(s_now);

        public List<Guid> Released { get; } = [];

        public void Load(Guid roomId, params ChatMessageItem[] rows) => _ = this.Call("SetRoomMessages", roomId, rows.ToList());

        /// <summary>Holds an unanswered send and shows its row, as a send does.</summary>
        public Guid Keep(Guid roomId, int disappearingSeconds = 0)
        {
            Guid clientMessageId = Guid.CreateVersion7();
            ChatMessageItem result = Msg(0) with { RoomId = roomId, IsMine = true, DeliveryState = MessageDeliveryState.NotConfirmed };
            object row = this.Call("Settle", new OutgoingMessage(roomId, clientMessageId, "giữ"), result, disappearingSeconds)!;
            _ = this.Call("Put", roomId, row, true);
            return clientMessageId;
        }

        public void Forget(Guid roomId) => _ = this.Call("ForgetMessages", roomId);

        public void Clear(Guid openRoomId) => _ = this.Call("ClearMessages", openRoomId);

        public void Reload(Guid roomId, IReadOnlyList<ChatMessageItem> loaded)
            => _ = this.Call("ApplyReloadedMessages", roomId, this.Rows(roomId).ToList(), loaded, false, false, false, Array.Empty<ChatMessageItem>());

        public bool TryBeginSendAgain(Guid clientMessageId) => (bool)this.Call("TryBeginSendAgain", clientMessageId, null)!;

        public bool HasLoaded(Guid roomId) => (bool)this.Call("HasLoadedMessages", roomId)!;

        public bool IsKept(Guid clientMessageId) => (bool)s_keptType.GetMethod("Contains")!.Invoke(_kept, [clientMessageId])!;

        public IReadOnlyList<ChatMessageItem> Rows(Guid roomId) => (IReadOnlyList<ChatMessageItem>)this.Call("CopyMessages", roomId)!;

        private static Type TypeOf(string name)
            => typeof(WorkspaceViewModel).Assembly.GetType("Nx.UI.ViewModels.Workspace.State." + name, throwOnError: true)!;

        private object? Call(string method, params object?[] args) => s_timelinesType.GetMethod(method)!.Invoke(_timelines, args);
    }
}
