// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceReconnectTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c001");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task Initialize_WhileReconnecting_RendersCacheAndMakesNoNetworkCall()
    {
        IWorkspaceSession session = CreateSession(withConnection: true);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            _ = Assert.Single(vm.Conversations);
            Assert.True(vm.IsReconnecting);
            _ = await session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConnectionRestored_RunsNetworkSyncOnce()
    {
        IWorkspaceSession session = CreateSession(withConnection: true);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
            await Spin(() => session.ReceivedCalls().Any(IsLoadRooms)).ConfigureAwait(true);
            for (int i = 0; i < 200; i++)
            {
                await Task.Yield();
            }

            Assert.Equal(1, session.ReceivedCalls().Count(IsLoadRooms));
            Assert.False(vm.IsReconnecting);
        }
    }

    [Fact]
    public async Task StateReconnecting_SetsIsReconnecting_AndConnectedClearsIt()
    {
        IWorkspaceSession session = CreateSession(withConnection: true);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.IsReconnecting);

            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
            Assert.True(vm.IsReconnecting);

            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
            Assert.False(vm.IsReconnecting);
        }
    }

    [Fact]
    public async Task SessionWithoutConnectionCapability_BehavesAsBefore()
    {
        IWorkspaceSession session = CreateSession(withConnection: false);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            Assert.False(vm.IsReconnecting);
            _ = await session.Received(1).LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    private static bool IsLoadRooms(NSubstitute.Core.ICall call) => call.GetMethodInfo().Name == nameof(IWorkspaceSession.LoadRoomsAsync);

    private static async Task Spin(Func<bool> condition)
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "timed out");
            await Task.Yield();
        }
    }

    private WorkspaceViewModel Create(IWorkspaceSession session)
        => new(session, new SynchronousUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);

    private static IWorkspaceSession CreateSession(bool withConnection)
    {
        IWorkspaceSession session = withConnection
            ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>()
            : Substitute.For<IWorkspaceSession>();
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh",
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Org",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}
