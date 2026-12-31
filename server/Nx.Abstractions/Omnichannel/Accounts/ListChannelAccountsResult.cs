// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Result of listing channel accounts.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Accounts">The accounts of the caller's organization; state reason and last connection time are cleared for callers who cannot manage channel accounts.</param>
/// <param name="CallerCanManage">Whether the caller holds channel account management.</param>
/// <param name="PollFeatures">What this server lets agents do with polls.</param>
/// <param name="FriendAnswersEnabled">Whether this server lets agents answer received friend requests.</param>
public readonly record struct ListChannelAccountsResult(OpStatus Status, IReadOnlyList<ChannelAccountRecord> Accounts, bool CallerCanManage, ChannelPollFeatures PollFeatures = ChannelPollFeatures.None, bool FriendAnswersEnabled = false);
