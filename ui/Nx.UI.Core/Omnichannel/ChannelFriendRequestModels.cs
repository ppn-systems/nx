// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.UI.Core.Omnichannel;

/// <summary>Answer to a lookup, send or undo start packet. Carries no phone number.</summary>
public sealed record ChannelFriendRequestStart(OpStatus Status, ChannelFriendRequestRefusal Refusal, Guid RequestId);

/// <summary>Answer to one status poll. Carries no phone number.</summary>
public sealed record ChannelFriendRequestPoll(OpStatus Status, ChannelFriendRequestStatus RequestStatus, string DisplayName, string ErrorCode);

/// <summary>One friend request sent in this session (in memory only, never persisted).</summary>
public sealed record SentFriendRequest(Guid RequestId, Guid ChannelAccountId, string DisplayName);
