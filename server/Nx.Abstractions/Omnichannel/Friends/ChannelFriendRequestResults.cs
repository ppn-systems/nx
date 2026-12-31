// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Abstractions.Omnichannel.Friends;

/// <summary>Result of starting a friend lookup or friend request.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Refusal">Why nothing was queued, or <see cref="ChannelFriendRequestRefusal.None"/>.</param>
/// <param name="RequestId">The request id to poll when <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct ChannelFriendRequestStarted(OpStatus Status, ChannelFriendRequestRefusal Refusal, Guid RequestId);

/// <summary>Status of a friend lookup or friend request; it never carries a phone, a greeting or a provider user id.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="RequestStatus">Progress or outcome.</param>
/// <param name="DisplayName">Display name of the found user; empty unless found.</param>
/// <param name="ErrorCode">Short failure code, or empty.</param>
public sealed record ChannelFriendRequestOutcome(OpStatus Status, ChannelFriendRequestStatus RequestStatus, string DisplayName, string ErrorCode);
