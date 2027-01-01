// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Loading;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceReconnectTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c001");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [SingleThreadFact]
    public async Task Initialize_WhileReconnecting_RendersCacheAndMakesNoNetworkCall()
    {
        IWorkspaceSession session = CreateSession(withConnection: true);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            _ = Assert.Single(vm.ConversationList.Conversations);
            Assert.True(vm.IsReconnecting);
            _ = await session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task ConnectionRestored_RunsNetworkSyncOnce()
    {
        int loadRoomsCalls = 0;
        TaskCompletionSource firstCall = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource syncFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        IWorkspaceSession session = CreateSession(
            withConnection: true,
            loadRooms: async () =>
            {
                if (Interlocked.Increment(ref loadRoomsCalls) == 1)
                {
                    _ = firstCall.TrySetResult();
                    await release.Task.ConfigureAwait(false);
                }

                return [CreateRoom()];
            });

        // LoadMembersAsync is the last unconditional session call of the network sync; nothing after it awaits.
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(callInfo =>
        {
            _ = syncFinished.TrySetResult();
            return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]);
        });

        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);

        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            // Initialization while reconnecting must not hit the network; start counting from the restore.
            Assert.Equal(0, Volatile.Read(ref loadRoomsCalls));

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
            await firstCall.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            // A second restore while the first resync is still in flight must be swallowed by the guard.
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

            release.SetResult();
            await syncFinished.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(1, Volatile.Read(ref loadRoomsCalls));
            Assert.False(vm.IsReconnecting);
        }
    }

    [SingleThreadFact]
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

    [SingleThreadFact]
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

    private WorkspaceViewModel Create(IWorkspaceSession session)
        => new(session, new SingleThreadUIDispatcher(), _loc, new FakeFilePickerService(), _time);

    private static ConversationRoomItem CreateRoom()
        => new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh",
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

    private static IWorkspaceSession CreateSession(bool withConnection, Func<Task<IReadOnlyList<ConversationRoomItem>>>? loadRooms = null)
    {
        IWorkspaceSession session = withConnection
            ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>()
            : Substitute.For<IWorkspaceSession>();
        ConversationRoomItem room = CreateRoom();
        SessionStub.SignIn(session);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = loadRooms is null
            ? session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]))
            : session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => loadRooms());
        return session;
    }
}
