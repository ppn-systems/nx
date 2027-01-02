// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Pins the public surface, the subscription order and the dispose order of <see cref="SocketWorkspaceSession"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class SocketWorkspaceSessionContractTests
{
    // IWorkspaceSession does not take these two in: production finds them with "session is ...", so a dropped one still compiles.
    [Fact]
    public void Session_ImplementsTheInterfacesFoundByATypeCheck()
    {
        Assert.True(typeof(ISessionConnectionWorkspaceSession).IsAssignableFrom(typeof(SocketWorkspaceSession)));
        Assert.True(typeof(IPushRegistrationWorkspaceSession).IsAssignableFrom(typeof(SocketWorkspaceSession)));
    }

    [Fact]
    public async Task DisposeAsync_DisposesSubscriptionsInReverseSubscribeOrderBeforeTheSocket()
    {
        SessionHarness h = new([]);
        await h.DisposeAsync().ConfigureAwait(true);

        string[] afterDispose = [.. h.Log.SkipWhile(e => e.StartsWith("Subscribe", StringComparison.Ordinal))];
        string[] expected =
        [
            .. SessionHarness.SubscribeOrder.Reverse().Select(n => "Dispose:" + n),
            "SocketDispose",
        ];
        Assert.Equal(expected, afterDispose);

        int featureCallsBefore = h.Socket.FeatureCalls().Count();
        int callsBefore = h.Socket.ReceivedCalls().Count();
        int logBefore = h.Log.Count;
        await h.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(logBefore, h.Log.Count);
        Assert.Equal(callsBefore, h.Socket.ReceivedCalls().Count());
        Assert.Equal(featureCallsBefore, h.Socket.FeatureCalls().Count());
    }

    [Fact]
    public async Task SetRoomNotifyLevelAsync_ForwardsToTheSocketOnce()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            using CancellationTokenSource cts = new();
            _ = h.Socket.Rooms.SetRoomNotifyLevelAsync(SessionHarness.Room, NotifyLevel.Mentions, cts.Token).Returns(OpStatus.Forbidden);

            OpStatus actual = await h.Session.RoomPreferences.SetRoomNotifyLevelAsync(SessionHarness.Room, NotifyLevel.Mentions, cts.Token).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, actual);
            _ = h.Socket.Rooms.Received(1).SetRoomNotifyLevelAsync(SessionHarness.Room, NotifyLevel.Mentions, cts.Token);
        }
    }
}
