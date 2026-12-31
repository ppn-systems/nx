// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Polls;

/// <summary>A provider event about a poll of a group.</summary>
/// <param name="ProviderPollId">Provider poll id.</param>
/// <param name="Created">Whether the event is the creation of the poll; any other event is about an existing one.</param>
public sealed record InboundPoll(long ProviderPollId, bool Created);
