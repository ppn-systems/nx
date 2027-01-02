// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeChannelRecall? _channelRecallCalls;

    /// <inheritdoc />
    public IChannelMessageRecallWorkspaceSession ChannelRecall => _channelRecallCalls ??= new FakeChannelRecall();

    private sealed class FakeChannelRecall : IChannelMessageRecallWorkspaceSession
    {
        /// <inheritdoc />
        public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
