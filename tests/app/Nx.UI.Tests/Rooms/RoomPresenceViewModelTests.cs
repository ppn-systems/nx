// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

public sealed class RoomPresenceViewModelTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeRoomPresence _source = new();
    private readonly FakeActiveRoom _active = new();
    private readonly LocalizationService _loc = new() { Locale = AppLocale.English };
    private readonly Guid _self = Guid.CreateVersion7();
    private readonly List<ConversationMemberItem> _members = [];
    private readonly List<Guid> _rebuilds = [];
    private bool _typingEnabled = true;

    public void Dispose() => _source.Dispose();

    [Fact]
    public void OutgoingTrue_IsThrottledToOnePerThreeSeconds()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid room = this.Open(ConversationKind.Direct);

        vm.SendTyping(room, true);
        _time.Advance(TimeSpan.FromSeconds(1));
        vm.SendTyping(room, true);
        _time.Advance(TimeSpan.FromSeconds(1.9));
        vm.SendTyping(room, true);
        _time.Advance(TimeSpan.FromSeconds(0.2));
        vm.SendTyping(room, true);
        vm.SendTyping(room, false);
        vm.SendTyping(room, false);

        Assert.Equal([(room, true), (room, true), (room, false)], _source.Sent);
    }

    [Fact]
    public void TypingPreferenceOff_SendsNothing()
    {
        _typingEnabled = false;
        using RoomPresenceViewModel vm = this.Create();
        Guid room = this.Open(ConversationKind.Direct);

        vm.SendTyping(room, true);
        vm.SendTyping(room, false);

        Assert.Empty(_source.Sent);
    }

    [Fact]
    public void TypingLabel_FormatsOneTwoAndMany()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid room = this.Open(ConversationKind.PrivateChannel);
        Guid an = this.Member("An");
        Guid binh = this.Member("Binh");
        Guid cuong = this.Member("Cuong");

        _source.RaiseTyping(room, an, true);
        Assert.Equal("An is typing…", vm.TypingLabel);

        _source.RaiseTyping(room, binh, true);
        Assert.Equal("An and Binh are typing…", vm.TypingLabel);

        _source.RaiseTyping(room, cuong, true);
        Assert.Equal("Several people are typing…", vm.TypingLabel);

        _source.RaiseTyping(room, an, false);
        _source.RaiseTyping(room, binh, false);
        _source.RaiseTyping(room, cuong, false);
        Assert.Equal(string.Empty, vm.TypingLabel);

        _source.RaiseTyping(room, an, true);
        _time.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(string.Empty, vm.TypingLabel);
    }

    [Fact]
    public void ReadReceiptPush_UpdatesSeenWithoutReload()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 0 }, []);
        Guid room = this.Open(ConversationKind.Direct);
        ChatMessageItem mine = this.Message(room, 4);
        Assert.Equal(1, _source.LoadCount);
        Assert.Equal(MessageDeliveryState.Sent, vm.ApplySeen(_active.ActiveRoom!, [mine])[0].DeliveryState);

        _source.RaiseRead(room, other, 4);

        Assert.Equal(1, _source.LoadCount);
        Assert.Equal(MessageDeliveryState.Seen, vm.ApplySeen(_active.ActiveRoom!, [mine])[0].DeliveryState);
        Assert.Contains(room, _rebuilds);
    }

    [Fact]
    public void LargeRoom_LoadsAggregateOncePerOpenAndNeverOnPush()
    {
        using RoomPresenceViewModel vm = this.Create();
        _source.Summary = new RoomReadReceiptSummary(true, true, new Dictionary<Guid, long>(), [3L, 5L, 9L]);
        Guid room = this.Open(ConversationKind.PublicChannel);
        ChatMessageItem mine = this.Message(room, 5);
        _rebuilds.Clear();

        _source.RaiseRead(room, Guid.CreateVersion7(), 99);
        _active.Raise();

        Assert.Equal(1, _source.LoadCount);
        Assert.Equal(2, vm.ReadSummary!.AnonymousReadSeqs.Count(static s => s >= 5));
        Assert.Equal("Seen by 2", vm.SeenByDetailText(mine));
        Assert.Equal(MessageDeliveryState.Sent, vm.ApplySeen(_active.ActiveRoom!, [mine])[0].DeliveryState);
        Assert.Empty(_rebuilds);
    }

    [Fact]
    public void DuplicateReceipt_DoesNotRebuildOrReplaceSummary()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 4 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 4)]);
        _rebuilds.Clear();
        RoomReadReceiptSummary? before = vm.ReadSummary;

        _source.RaiseRead(room, other, 4);
        _source.RaiseRead(room, other, 2);

        Assert.Empty(_rebuilds);
        Assert.Same(before, vm.ReadSummary);
    }

    [Fact]
    public void ReceiptBelowLatestOwn_UpdatesSummaryWithoutRebuild()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 0 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        ChatMessageItem mine = this.Message(room, 5);
        _ = vm.ApplySeen(_active.ActiveRoom!, [mine]);
        _rebuilds.Clear();

        _source.RaiseRead(room, other, 3);

        Assert.Empty(_rebuilds);
        Assert.Equal(3, vm.ReadSummary!.MemberReadSeqs[other]);

        _source.RaiseRead(room, other, 5);

        Assert.Equal([room], _rebuilds);
        Assert.Equal(MessageDeliveryState.Seen, vm.ApplySeen(_active.ActiveRoom!, [mine])[0].DeliveryState);
    }

    [Fact]
    public void ReceiptAlreadyAboveLatestOwn_UpdatesSummaryWithoutRebuild()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 4 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 4)]);
        _rebuilds.Clear();

        _source.RaiseRead(room, other, 9);

        Assert.Empty(_rebuilds);
        Assert.Equal(9, vm.ReadSummary!.MemberReadSeqs[other]);
    }

    [Fact]
    public void ReceiptFromUnknownReaderBelowLatestOwn_DoesNotRebuild()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid stranger = this.Member("Binh");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long>(), []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 5)]);
        _rebuilds.Clear();

        _source.RaiseRead(room, stranger, 3);

        Assert.Empty(_rebuilds);
        Assert.Equal(3, vm.ReadSummary!.MemberReadSeqs[stranger]);
    }

    [Fact]
    public void ReceiptFromUnknownReaderReachingLatestOwn_Rebuilds()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid stranger = this.Member("Binh");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long>(), []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 5)]);
        _rebuilds.Clear();

        _source.RaiseRead(room, stranger, 5);

        Assert.Equal([room], _rebuilds);
    }

    [Fact]
    public void ReceiptBeforeFirstProjection_RebuildsToBeSafe()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 0 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _rebuilds.Clear();

        _source.RaiseRead(room, other, 1);

        Assert.Equal([room], _rebuilds);
    }

    [Fact]
    public void NoOwnMessage_ReceiptDoesNotRebuild()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 0 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        ChatMessageItem theirs = this.Message(room, 3) with { IsMine = false };
        _ = vm.ApplySeen(_active.ActiveRoom!, [theirs]);
        _rebuilds.Clear();

        _source.RaiseRead(room, other, 3);

        Assert.Empty(_rebuilds);
        Assert.Equal(3, vm.ReadSummary!.MemberReadSeqs[other]);
    }

    [Fact]
    public void NewOwnMessageRaisesThreshold()
    {
        using RoomPresenceViewModel vm = this.Create();
        Guid other = this.Member("An");
        _source.Summary = new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [other] = 0 }, []);
        Guid room = this.Open(ConversationKind.PrivateChannel);
        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 4)]);
        _rebuilds.Clear();
        _source.RaiseRead(room, other, 2);
        Assert.Empty(_rebuilds);

        _ = vm.ApplySeen(_active.ActiveRoom!, [this.Message(room, 4), this.Message(room, 8)]);
        _source.RaiseRead(room, other, 6);
        Assert.Empty(_rebuilds);

        _source.RaiseRead(room, other, 8);
        Assert.Equal([room], _rebuilds);
    }

    private RoomPresenceViewModel Create()
        => new(
            _source,
            _active,
            () => _members,
            _self,
            () => _typingEnabled,
            new FakeSynchronousUIDispatcher(),
            _time,
            _loc,
            room => _rebuilds.Add(room.RoomId));

    private Guid Open(ConversationKind kind)
    {
        Guid room = Guid.CreateVersion7();
        _active.ActiveRoom = new ConversationRoomItem
        {
            RoomId = room,
            Section = WorkspaceSection.InternalChat,
            Kind = kind,
            Title = "room",
        };
        _active.ActiveRoomId = room;
        return room;
    }

    private Guid Member(string name)
    {
        Guid id = Guid.CreateVersion7();
        _members.Add(new ConversationMemberItem { MemberId = id, DisplayName = name });
        return id;
    }

    private ChatMessageItem Message(Guid room, long seq)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room,
            RoomSeq = seq,
            SenderId = _self,
            SenderName = "me",
            IsMine = true,
        };

    private sealed class FakeActiveRoom : IActiveRoomContext, INotifyPropertyChanged
    {
        private Guid _activeRoomId;

        public event PropertyChangedEventHandler? PropertyChanged;

        public Guid ActiveRoomId
        {
            get => _activeRoomId;
            set
            {
                _activeRoomId = value;
                this.Raise();
            }
        }

        public ConversationRoomItem? ActiveRoom { get; set; }

        public bool IsOmnichannelRoom => false;

        public void Raise() => this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.ActiveRoomId)));
    }
}
