// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>Friend requests of the fake workspace: no test sends one through it.</summary>
internal sealed class FakeWorkspaceFriendRequestClient : IChannelFriendRequestClient
{
    public Task<ChannelFriendRequestStart> FindByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<ChannelFriendRequestStart> SendAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<ChannelFriendRequestStart> UndoAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<ChannelFriendRequestPoll> GetAsync(Guid requestId, CancellationToken ct = default)
        => throw new NotSupportedException();
}

/// <summary>Groups of the fake workspace: none names a participant.</summary>
internal sealed class FakeWorkspaceGroupParticipantClient : IGroupParticipantClient
{
    public Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default)
        => Task.FromResult(new GroupParticipantList(OpStatus.Ok, 0, false, []));
}

/// <summary>Older history of the fake workspace's customer conversations: there is none.</summary>
internal sealed class FakeWorkspaceHistoryClient : IConversationHistoryClient
{
    public Task<ConversationHistoryPage> LoadOlderAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => Task.FromResult(new ConversationHistoryPage(
            OpStatus.Ok, ConversationHistoryLoadState.Unavailable, [], Task.FromResult(ConversationHistoryFetchOutcome.Exhausted)));
}

/// <summary>Agent availability of the fake workspace: nobody is listed and nothing changes.</summary>
internal sealed class FakeWorkspaceAvailabilityClient : IAgentAvailabilityClient
{
    public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default)
        => Task.FromResult<(OpStatus, System.Collections.Generic.IReadOnlyList<AgentAvailabilityItem>)>((OpStatus.Ok, []));

    public Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default)
        => throw new NotSupportedException();

    public IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged) => new Subscription();

    private sealed class Subscription : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
