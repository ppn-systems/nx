// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

/// <summary>A substitute session with a connection that records who is subscribed to it and how often it was disposed.</summary>
internal sealed class ConnectedSessionProbe
{
    private readonly List<Action> _ended = [];
    private readonly List<Action<WorkspaceConnectionState>> _stateChanged = [];
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConnectedSessionProbe(string scopeKey = "0123456789abcdef", WorkspaceConnectionState state = WorkspaceConnectionState.Reconnecting, bool registersPush = false, Guid? organizationId = null, string organization = "Organization")
    {
        this.Session = registersPush
            ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, IPushRegistrationWorkspaceSession>()
            : Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)this.Session;
        _ = this.Session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = scopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = organizationId ?? Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = organization,
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = this.Session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
#pragma warning disable CA2012 // NSubstitute records the call; the returned task is completed.
        _ = this.Session.DisposeAsync().Returns(call =>
        {
            this.Disposals++;
            _ = _disposed.TrySetResult();
            return new ValueTask(this.DisposalGate);
        });
#pragma warning restore CA2012
        _ = connection.ConnectionState.Returns(state);
        _ = connection.SignOutAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        connection.When(c => c.SessionEnded += Arg.Any<Action>()).Do(call => _ended.Add(call.Arg<Action>()));
        connection.When(c => c.SessionEnded -= Arg.Any<Action>()).Do(call => _ = _ended.Remove(call.Arg<Action>()));
        connection.When(c => c.ConnectionStateChanged += Arg.Any<Action<WorkspaceConnectionState>>())
            .Do(call => _stateChanged.Add(call.Arg<Action<WorkspaceConnectionState>>()));
        connection.When(c => c.ConnectionStateChanged -= Arg.Any<Action<WorkspaceConnectionState>>())
            .Do(call => _ = _stateChanged.Remove(call.Arg<Action<WorkspaceConnectionState>>()));
    }

    public IWorkspaceSession Session { get; }

    public int Disposals { get; private set; }

    /// <summary>Completes at the first disposal.</summary>
    public Task Disposed => _disposed.Task;

    /// <summary>A disposal counts at once but finishes only when this task does.</summary>
    public Task DisposalGate { get; set; } = Task.CompletedTask;

    /// <summary>Number of live connection subscriptions.</summary>
    public int Subscriptions => _ended.Count + _stateChanged.Count;

    public void EndSession()
    {
        foreach (Action handler in _ended.ToArray())
        {
            handler();
        }
    }

    public void ChangeState(WorkspaceConnectionState state)
    {
        foreach (Action<WorkspaceConnectionState> handler in _stateChanged.ToArray())
        {
            handler(state);
        }
    }
}
