// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    // The offline demo has no platform poll, so there is nothing to read and nothing that changes.
    /// <inheritdoc />
    public event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public bool CanReadChannelPolls => false;

    /// <inheritdoc />
    public Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => Task.FromResult(new ChannelPollRefresh(OpStatus.Unavailable));

    /// <inheritdoc />
    public bool CanActOnChannelPolls => false;

    /// <inheritdoc />
    public Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default)
        => Task.FromResult(ChannelPollActResult.NotSent);

    /// <inheritdoc />
    public Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => Task.FromResult(ChannelPollActResult.NotSent);

    /// <inheritdoc />
    public Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default)
        => Task.FromResult(ChannelPollActResult.NotSent);

    /// <inheritdoc />
    public string? ChannelPollMemberName(Guid memberId) => null;
}
