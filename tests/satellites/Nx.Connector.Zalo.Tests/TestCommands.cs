// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Proxies;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests;

/// <summary>The command side of the connector, composed as <c>Program</c> composes it: the shared pump over the Zalo router.</summary>
internal static class TestCommands
{
    public static ConnectorCommandPump Pump(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IChannelMessageStateStore states,
        IZaloClientFactory clients,
        IZaloSessionApi api,
        SessionMaterialProtector protector,
        IZaloRuntimeController runtimes,
        TimeProvider time,
        ILogger logger,
        ZaloHistoryCommandHandler history,
        IZaloSessionProvider? sessions = null,
        IChannelAccountAuditStore? audit = null,
        IChannelFriendRequestStore? friends = null,
        TimeSpan? callTimeout = null,
        ZaloProxyFactory? proxies = null,
        IEgressProxyStore? proxyAssignments = null,
        IChannelFriendInviteStore? invites = null)
    {
        ZaloCommandResultWriter results = new(commands, logger);
        ZaloAccountAuditor auditor = new(audit, time, logger);
        ZaloFriendTurns friendTurns = new();
        ZaloPollTurns pollTurns = new();
        ZaloAccountThrottle throttle = new();
        IChannelPollStore polls = Substitute.For<IChannelPollStore>();
        TimeSpan timeout = callTimeout ?? TimeSpan.FromSeconds(30);
        friends ??= Substitute.For<IChannelFriendRequestStore>();
        ZaloCommandRouter router = new(
            new ZaloLoginCommandHandler(accounts, clients, api, protector, runtimes, auditor, results, time, logger, callTimeout, proxies, proxyAssignments),
            new ZaloAccountCommandHandler(accounts, runtimes, auditor, results),
            new ZaloThreadCommandHandler(states, api, sessions, time, results, callTimeout),
            new ZaloFriendRequestCommandHandler(friends, api, sessions, friendTurns, results, time, logger, callTimeout),
            new ZaloFriendAnswerCommandHandler(friends, invites ?? Substitute.For<IChannelFriendInviteStore>(), api, sessions, friendTurns, results, time, logger, callTimeout),
            history,
            new ZaloPollReadCommandHandler(commands, polls, api, sessions, throttle, timeout, time, logger, pollTurns),
            new ZaloPollActionCommandHandler(commands, polls, Substitute.For<IChannelPollActionStore>(), api, sessions, throttle, pollTurns, timeout, time, logger),
            new ZaloProxyCheckCommandHandler(proxies, results),
            results);
        return new ConnectorCommandPump(commands, ChannelKind.ZaloPersonal, router.HandleAsync, time, logger);
    }
}
