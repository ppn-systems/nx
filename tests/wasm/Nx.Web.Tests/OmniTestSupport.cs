// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;

namespace Nx.Web.Tests;

/// <summary>Builders for omnichannel test doubles and a recorder for the callbacks a screen subscribes.</summary>
internal static class OmniTestSupport
{
    public static OmniChannelAccountSnapshot Account(
        string name,
        ChannelAccountState state,
        string reason = "",
        ChannelKind kind = ChannelKind.ZaloPersonal,
        Guid? id = null)
        => new(id ?? Guid.CreateVersion7(), kind, name, state, reason, 1_700_000_000_000);

    public static IOmnichannelSocketClient ClientWithAccounts(params OmniChannelAccountSnapshot[] accounts)
    {
        IOmnichannelSocketClient client = Substitute.For<IOmnichannelSocketClient>();
        _ = client.ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new ListOmniChannelAccountsOutcome(OpStatus.Ok, accounts)));
        _ = client.DisconnectOmniChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = client.ReconnectOmniChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        return client;
    }

}
