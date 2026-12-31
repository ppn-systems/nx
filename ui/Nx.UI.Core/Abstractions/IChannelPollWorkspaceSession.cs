// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>The polls of a platform's groups: shown, and read again only when a member asks.</summary>
public interface IChannelPollWorkspaceSession
{
    /// <summary>Raised with the conversation, the message and the poll when the stored poll changed.</summary>
    event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged;

    /// <summary>Whether the server reads the results of these polls; without it no button is offered.</summary>
    bool CanReadChannelPolls { get; }

    /// <summary>Asks for the results of the poll of one message. A new state arrives through <see cref="ChannelPollChanged"/>.</summary>
    Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default);
}
