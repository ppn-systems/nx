// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>Client outcome of a friend lookup, send or undo start packet.</summary>
public sealed record ChannelFriendRequestStartOutcome(OpStatus Status, ChannelFriendRequestRefusal Refusal, Guid RequestId);

/// <summary>Client outcome of one status poll of a friend lookup, request or withdrawal.</summary>
public sealed record ChannelFriendRequestPollOutcome(OpStatus Status, ChannelFriendRequestStatus RequestStatus, string DisplayName, string ErrorCode);
