// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>One friend event of a channel account, applied to the inbox.</summary>
/// <param name="ChannelAccountId">The account.</param>
/// <param name="ProviderThreadId">The direct thread of the other person.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Actor">Which side did it.</param>
/// <param name="Body">For a request, the greeting or the placeholder word; otherwise empty.</param>
/// <param name="ControlId">The provider's id of the event, or <see langword="null"/> when it had none.</param>
/// <param name="ProviderAt">The provider's time of the event, or <see langword="null"/> when it had none.</param>
public sealed record InboundFriendEventInput(
    Guid ChannelAccountId,
    string ProviderThreadId,
    ChannelFriendEventKind Kind,
    ChannelFriendActor Actor,
    string Body = "",
    string? ControlId = null,
    DateTimeOffset? ProviderAt = null);
