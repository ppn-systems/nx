// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Contacts;

/// <summary>
/// Outcome of <see cref="Chat.Abstractions.IContactSocketClient.SendFriendRequestAsync"/>.
/// </summary>
public sealed record SendFriendRequestOutcome(OpStatus Status, Guid RequestId, bool AutoAccepted)
{
    /// <summary>True when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
