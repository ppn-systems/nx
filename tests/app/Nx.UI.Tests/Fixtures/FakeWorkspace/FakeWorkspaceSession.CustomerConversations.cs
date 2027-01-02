// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeCustomerConversations? _customerConversationsCalls;

    /// <inheritdoc />
    public ICustomerConversationWorkspaceSession CustomerConversations => this.Conversations;

    private FakeCustomerConversations Conversations => _customerConversationsCalls ??= new FakeCustomerConversations();

    private sealed class FakeCustomerConversations : ICustomerConversationWorkspaceSession
    {
        /// <inheritdoc />
        public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

        public void RaiseChanged(ConversationRoomItem room) => this.OmnichannelConversationChanged?.Invoke(room);

        // The fake has no catch-up, so there is nothing to subscribe to.
        /// <inheritdoc />
        public event Action<Guid>? OmnichannelMessagesCaughtUp
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public event Action<Guid>? OmnichannelConversationGone
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
            Guid roomId,
            IReadOnlyList<Guid> assigneeMemberIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
