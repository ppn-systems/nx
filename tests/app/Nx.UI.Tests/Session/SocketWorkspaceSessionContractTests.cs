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
using Nx.UI.Core.Abstractions;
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
    [Fact]
    public void Session_ImplementsEveryWorkspaceInterface()
    {
        Type session = typeof(SocketWorkspaceSession);
        Type[] required =
        [
            typeof(IWorkspaceSession),
            typeof(IPushRegistrationWorkspaceSession),
            typeof(ISessionConnectionWorkspaceSession),
            typeof(IChatWorkspaceSession),
            typeof(IOmnichannelWorkspaceSession),
            typeof(IAccountWorkspaceSession),
            typeof(IConversationLabelWorkspaceSession),
            typeof(IProfileWorkspaceSession),
            typeof(IRoomManagementWorkspaceSession),
            typeof(IObjectStorageWorkspaceSession),
            typeof(IRoomBoardWorkspaceSession),
            typeof(IRoomPreferenceWorkspaceSession),
            typeof(IContactWorkspaceSession),
            typeof(ILocalCacheWorkspaceSession),
            typeof(IAsyncDisposable),
        ];

        foreach (Type contract in required)
        {
            Assert.True(contract.IsAssignableFrom(session), $"{session.Name} must implement {contract.Name}.");
        }
    }

    [Fact]
    public async Task Constructor_SubscribesInTheSameOrder()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            string[] subscribes = [.. h.Log.Where(e => e.StartsWith("Subscribe", StringComparison.Ordinal))];
            Assert.Equal(SessionHarness.SubscribeOrder, subscribes);
            Assert.Equal(SessionHarness.SubscribeOrder.Length, subscribes.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public async Task DisposeAsync_IsIdempotent_AndDisposesEachSubscriptionOnce()
    {
        SessionHarness h = new([]);
        await h.DisposeAsync().ConfigureAwait(true);
        string[] first = [.. h.Log];

        await h.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(first, h.Log);
        Assert.Equal(SessionHarness.SubscribeOrder.Length, h.Log.Count(e => e.StartsWith("Dispose:", StringComparison.Ordinal)));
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

            OpStatus actual = await h.Session.SetRoomNotifyLevelAsync(SessionHarness.Room, NotifyLevel.Mentions, cts.Token).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, actual);
            _ = h.Socket.Rooms.Received(1).SetRoomNotifyLevelAsync(SessionHarness.Room, NotifyLevel.Mentions, cts.Token);
        }
    }
}
