// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

public sealed class ProxyDirectoryTests
{
    [Fact]
    public async Task Clear_ForgetsTheList_AndAReadStillRunningDoesNotBringItBack()
    {
        EgressProxySnapshot proxy = new(Guid.CreateVersion7(), "Hanoi", EgressProxyKind.Http, "proxy.test", 8080, false, 0, EgressProxyCheckOutcome.None, 0);
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [proxy], true)));
        ProxyDirectory directory = new(() => client);
        await directory.LoadAsync().ConfigureAwait(true);
        Assert.True(directory.IsLoaded);
        TaskCompletionSource<ListEgressProxiesOutcome> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(answer.Task);
        Task running = directory.LoadAsync();

        directory.Clear();
        answer.SetResult(new ListEgressProxiesOutcome(OpStatus.Ok, [proxy], true));
        await running.ConfigureAwait(true);

        Assert.Empty(directory.Items);
        Assert.False(directory.IsLoaded);
    }
}
