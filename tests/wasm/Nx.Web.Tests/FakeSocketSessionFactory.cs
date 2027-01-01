// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Tests;

internal sealed class FakeSocketSessionFactory : ISocketSessionFactory
{
    private readonly Queue<ISocketSession> _queue = new();

    public int Created { get; private set; }

    public void Enqueue(ISocketSession session) => _queue.Enqueue(session);

    public ISocketSession Create()
    {
        this.Created++;
        return _queue.Count > 0 ? _queue.Dequeue() : NewSession();
    }

    public static ISocketSession NewSession()
    {
        ISocketSession session = Substitute.For<ISocketSession>();
        _ = session.ConnectAndNegotiateAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(System.Threading.Tasks.Task.FromResult(new WireHelloOutcome(WireHelloStatus.Ok, 0)));
        _ = session.IsNegotiated.Returns(true);
        // By default the current privacy notice is already acknowledged; the gate tests override this.
        _ = session.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(System.Threading.Tasks.Task.FromResult<PrivacyNoticeStatusSnapshot?>(new PrivacyNoticeStatusSnapshot(1, 1)));
        _ = session.Compliance.AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns(System.Threading.Tasks.Task.FromResult(OpStatus.Ok));
        _ = session.DeviceSessions.SubscribeSessionRevoked(Arg.Any<Action<SessionRevokeReason>>()).Returns(Substitute.For<IDisposable>());
        _ = session.Roles.SubscribeMemberPermissionsChanged(Arg.Any<Action<string[]>>()).Returns(Substitute.For<IDisposable>());
        return session;
    }
}
