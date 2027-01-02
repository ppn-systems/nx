// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeChannelPolls? _channelPollCalls;

    /// <inheritdoc />
    public IChannelPollWorkspaceSession ChannelPolls => _channelPollCalls ??= new FakeChannelPolls();

    private sealed class FakeChannelPolls : IChannelPollWorkspaceSession
    {
        // The offline demo has no platform poll, so there is nothing to read and nothing that changes.
        public event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged
        {
            add { }
            remove { }
        }

        public bool CanReadChannelPolls => false;

        public Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public bool CanActOnChannelPolls => false;

        public Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default)
            => throw new NotSupportedException();

        public string? ChannelPollMemberName(Guid memberId)
            => throw new NotSupportedException();
    }
}
