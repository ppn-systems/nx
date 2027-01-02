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
    private FakeChannelAccounts? _channelAccountsCalls;

    /// <inheritdoc />
    public IChannelAccountWorkspaceSession ChannelAccounts => _channelAccountsCalls ??= new FakeChannelAccounts();

    private sealed class FakeChannelAccounts : IChannelAccountWorkspaceSession
    {
        /// <inheritdoc />
        /// <remarks>Always false: the fake holds every omnichannel permission node.</remarks>
        public bool IsChannelAccountManager(Guid channelAccountId) => false;

        /// <inheritdoc />
        public bool HasNoChannelAccount => false;

        /// <inheritdoc />
        /// <remarks>Never raised: the fake has no channel accounts.</remarks>
        public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]);

        /// <inheritdoc />
        public string? FindChannelAccountName(Guid channelAccountId)
            => channelAccountId == FakeWorkspaceData.SeedChannelAccountId ? "PPN Systems" : null;
    }
}
