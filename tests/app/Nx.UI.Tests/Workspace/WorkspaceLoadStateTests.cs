// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>
/// What the parts of the workspace remember between two awaits and after dispose. They need the panes of a
/// workspace, so they are driven through one.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceLoadStateTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c001");

    private readonly IWorkspaceSession _session = Substitute.For<IWorkspaceSession>();
    private int _clipboardReads;

    public WorkspaceLoadStateTests()
    {
        _ = _session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = _session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = _session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = _session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = _session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = _session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = _session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = _session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = _session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = _session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = _session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = _session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
    }

    [Fact]
    public async Task ARoomOpenedFromTheStore_IsCompletedOnceWhenTheServerAnswers()
    {
        this.Store([Room()]);
        this.Serve([Room()]);

        WorkspaceViewModel vm = this.Create();
        await using (vm.ConfigureAwait(true))
        {
            vm.ApplyPreferences(new UserPreferences { SuggestClipboardLinks = true });
            await vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(1, _clipboardReads);

            await vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(1, _clipboardReads);
        }
    }

    [SingleThreadFact]
    public async Task ACatchUpThatEndsAfterDispose_ShowsNothing()
    {
        this.Serve([Room()]);
        _ = _session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(1)]));
        WorkspaceViewModel vm = this.Create(new SingleThreadUIDispatcher());
        await vm.InitializeAsync().ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> store = new();
        _ = _session.LoadCachedMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(store.Task);
        _session.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_room);

        await vm.DisposeAsync().ConfigureAwait(true);
        store.SetResult([Message(1), Message(2)]);

        _ = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
    }

    [SingleThreadFact]
    public async Task AStoredListThatArrivesAfterDispose_IsNotApplied()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> store = new();
        _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(store.Task);
        this.Serve([]);
        WorkspaceViewModel vm = this.Create(new SingleThreadUIDispatcher());
        Task loading = vm.InitializeAsync();

        await vm.DisposeAsync().ConfigureAwait(true);
        store.SetResult([Room()]);
        await loading.ConfigureAwait(true);

        Assert.Empty(vm.ConversationList.Conversations);
    }

    [Fact]
    public async Task WhatTheSessionPushedAndIsStillQueuedAtDispose_ChangesNothing()
    {
        this.Serve([Room()]);
        QueuedUIDispatcher dispatcher = new();
        WorkspaceViewModel vm = this.Create(dispatcher);
        await vm.InitializeAsync().ConfigureAwait(true);
        dispatcher.RunAll();
        ConversationRoomItem other = OtherRoom();
        _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(1));
        _session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(other);
        IReadOnlyList<ConversationLabelItem> labels = [new ConversationLabelItem { LabelId = Guid.Parse("01930000-0000-7000-8000-00000000d001"), Name = "nhãn" }];
        _session.LabelsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(labels);

        await vm.DisposeAsync().ConfigureAwait(true);
        dispatcher.RunAll();

        Assert.Empty(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
        _ = Assert.Single(vm.ConversationList.Conversations);
        Assert.Empty(vm.ConversationList.Labels.Items);
    }

    [SingleThreadFact]
    public async Task AListAskedForAfterDispose_IsNotApplied()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> store = new();
        _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(store.Task);
        this.Serve([Room()]);
        WorkspaceViewModel vm = this.Create(new SingleThreadUIDispatcher());
        Task loading = vm.InitializeAsync();

        await vm.DisposeAsync().ConfigureAwait(true);
        store.SetResult([]);
        await loading.ConfigureAwait(true);

        // Its token is new, so no cancellation stops it: only the closed workspace does.
        _ = await _session.Received(1).LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(vm.ConversationList.Conversations);
    }

    [Fact]
    public async Task ASelectionStillQueuedAtDispose_OpensNoRoom()
    {
        this.Serve([Room(), OtherRoom()]);
        QueuedUIDispatcher dispatcher = new();
        WorkspaceViewModel vm = this.Create(dispatcher);
        await vm.InitializeAsync().ConfigureAwait(true);
        dispatcher.RunAll();
        Guid open = vm.Room.ActiveRoomId;
        vm.ConversationList.SelectedConversation = vm.ConversationList.Conversations.Single(c => c.RoomId != open);

        await vm.DisposeAsync().ConfigureAwait(true);
        dispatcher.RunAll();

        Assert.Equal(open, vm.Room.ActiveRoomId);
    }

    [Fact]
    public async Task ALanguageChangeAfterDispose_RepaintsNothing()
    {
        this.Serve([Room() with { MemberCount = 3 }]);
        LocalizationService localization = new() { Locale = AppLocale.Vietnamese };
        WorkspaceViewModel vm = this.Create(localization: localization);
        await vm.InitializeAsync().ConfigureAwait(true);
        string subtitle = vm.Room.ActiveRoomSubtitle;
        Assert.Equal(localization.FormatMemberCount(3), subtitle);

        await vm.DisposeAsync().ConfigureAwait(true);
        localization.Locale = AppLocale.English;

        Assert.NotEqual(subtitle, localization.FormatMemberCount(3));
        Assert.Equal(subtitle, vm.Room.ActiveRoomSubtitle);
    }

    [Fact]
    public async Task ADirectRoom_HasNoSubtitle_InEitherLanguage()
    {
        this.Serve([Room() with { Kind = ConversationKind.Direct, MemberCount = 2 }]);
        LocalizationService localization = new() { Locale = AppLocale.Vietnamese };
        await using WorkspaceViewModel vm = this.Create(localization: localization);
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_room, vm.Room.ActiveRoomId);
        Assert.Equal(string.Empty, vm.Room.ActiveRoomSubtitle);

        localization.Locale = AppLocale.English;

        Assert.Equal(string.Empty, vm.Room.ActiveRoomSubtitle);
    }

    private WorkspaceViewModel Create(IUIDispatcher? dispatcher = null, LocalizationService? localization = null)
        => new(
            _session,
            dispatcher ?? new SynchronousUIDispatcher(),
            localization ?? new LocalizationService(),
            new InMemoryFilePickerService(),
            clipboardTextProvider: () =>
            {
                _clipboardReads++;
                return Task.FromResult<string?>(null);
            });

    private void Store(IReadOnlyList<ConversationRoomItem> rooms)
        => _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));

    private void Serve(IReadOnlyList<ConversationRoomItem> rooms)
        => _ = _session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));

    private static ConversationRoomItem Room()
        => new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh một",
            LastSeq = 1,
        };

    private static ConversationRoomItem OtherRoom()
        => Room() with { RoomId = Guid.Parse("01930000-0000-7000-8000-00000000c002"), Title = "kênh hai" };

    private static ChatMessageItem Message(long seq)
        => new()
        {
            MessageId = new Guid((int)seq, 0, 0, s_room.ToByteArray()[8..]),
            RoomId = s_room,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = Guid.Parse("01930000-0000-7000-8000-000000000003"),
            SenderName = "Đồng nghiệp",
            Body = $"m{seq}",
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero),
        };
}
