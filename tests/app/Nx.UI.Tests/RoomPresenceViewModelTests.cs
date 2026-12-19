// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

public sealed class RoomPresenceViewModelTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly ShowcaseRoomPresence _source = new();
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

    private RoomPresenceViewModel Create()
        => new(
            _source,
            _active,
            () => _members,
            _self,
            () => _typingEnabled,
            new SynchronousUIDispatcher(),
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
