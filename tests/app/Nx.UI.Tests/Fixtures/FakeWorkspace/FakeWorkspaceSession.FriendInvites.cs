// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeFriendInvites? _friendInvitesCalls;

    /// <inheritdoc />
    public IChannelFriendInviteWorkspaceSession FriendInvites => _friendInvitesCalls ??= new FakeFriendInvites();

    private sealed class FakeFriendInvites : IChannelFriendInviteWorkspaceSession
    {
        /// <inheritdoc />
        public event Action<Guid, Guid, ChannelFriendInviteItem>? ChannelFriendInviteChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public bool? CanAnswerChannelFriendInvites => true;

        /// <inheritdoc />
        public Task<ChannelFriendInviteReply> AnswerChannelFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
