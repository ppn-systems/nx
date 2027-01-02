// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => throw new NotSupportedException();

    private FakeMessageActions? _messageActionsCalls;

    /// <inheritdoc />
    public IChatMessageActionWorkspaceSession MessageActions => _messageActionsCalls ??= new FakeMessageActions(this);

    private sealed class FakeMessageActions(FakeWorkspaceSession session) : IChatMessageActionWorkspaceSession
    {
        /// <inheritdoc />
        public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        {
            _ = ct;
            bool removed = session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list) && list.RemoveAll(m => m.MessageId == messageId) > 0;
            return Task.FromResult(removed ? OpStatus.Ok : OpStatus.NotFound);
        }

        /// <inheritdoc />
        public Task<OpStatus> SetMessagePinnedAsync(
            Guid roomId,
            Guid messageId,
            bool isPinned,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
