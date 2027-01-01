// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;

namespace Nx.Socket.Omnichannel.Accounts;

/// <summary>
/// Client outcome of <c>ListChannelAccounts</c>.
/// </summary>
public sealed record ListChannelAccountsOutcome(
    OpStatus Status,
    IReadOnlyList<ChannelAccountSnapshot> Accounts,
    bool CallerCanManage,
    ChannelPollFeatures PollFeatures = ChannelPollFeatures.None,
    bool FriendAnswersEnabled = false)
{
    /// <summary>Gets a value indicating whether the list succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
