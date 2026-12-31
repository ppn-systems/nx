// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Blocked friend attempts of one channel account inside a window.</summary>
/// <param name="Count">Number of blocked rows in the window.</param>
/// <param name="LastBlockedAt">Latest time a row was blocked, or <see langword="null"/> when there is none.</param>
public readonly record struct ChannelFriendBlockStreak(int Count, DateTimeOffset? LastBlockedAt);
