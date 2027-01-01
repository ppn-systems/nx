// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Socket.Omnichannel.Messages;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

/// <summary>What the socket client keeps of a provider poll.</summary>
public sealed class SocketSessionChannelPollTests
{
    [Fact]
    public void Reply_IsCopiedOptionByOption()
    {
        Guid commandId = Guid.CreateVersion7();
        using RefreshChannelPollReply reply = new()
        {
            Status = OpStatus.Ok,
            CommandId = commandId,
            Poll = new ChannelPollWire
            {
                HasPoll = true,
                Options = ["Phở", "Bún"],
                Counts = [3, 1],
                Chosen = [true, false],
                OptionsCut = true,
                Multiple = true,
                Anonymous = true,
                ResultHidden = true,
                IsOwn = true,
                IsClosed = true,
                IsOutdated = true,
                ClosesAtUnixMs = 11,
                RefreshedAtUnixMs = 12,
                Version = 13,
            },
        };

        RefreshChannelPollOutcome outcome = ChannelMessageSocketClient.CopyRefreshChannelPoll(reply);
        reply.Poll.Options[0] = "changed";

        Assert.True(outcome.IsOk);
        Assert.Equal(commandId, outcome.CommandId);
        Assert.Equal([new("Phở", 3, true), new("Bún", 1, false)], outcome.Poll!.Options);
        Assert.True(outcome.Poll is { OptionsCut: true, Multiple: true, Anonymous: true, ResultHidden: true, IsOwn: true, IsClosed: true, IsOutdated: true });
        Assert.Equal((11L, 12L, 13), (outcome.Poll.ClosesAtUnixMs, outcome.Poll.RefreshedAtUnixMs, outcome.Poll.Version));
    }

    [Fact]
    public void AMessageThatIsNoPoll_HasNone()
        => Assert.Null(ChannelMessageSocketClient.CopyChannelPoll(new ChannelPollWire()));
}
