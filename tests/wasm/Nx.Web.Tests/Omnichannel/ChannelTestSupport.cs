// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.Tests.Omnichannel;

/// <summary>Builders for omnichannel test doubles and a recorder for the callbacks a screen subscribes.</summary>
internal static class ChannelTestSupport
{
    public static ChannelAccountSnapshot Account(
        string name,
        ChannelAccountState state,
        string reason = "",
        ChannelKind kind = ChannelKind.ZaloPersonal,
        Guid? id = null,
        Guid manager = default)
        => new(id ?? Guid.CreateVersion7(), kind, name, state, reason, 1_700_000_000_000, manager);

    public static IChannelAccountSocketClient ClientWithAccounts(params ChannelAccountSnapshot[] accounts)
    {
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, accounts, true)));
        _ = client.DisconnectChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = client.ReconnectChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true)));
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        return client;
    }

}
