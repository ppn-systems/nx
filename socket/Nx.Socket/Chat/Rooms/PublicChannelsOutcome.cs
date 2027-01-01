// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Rooms;

/// <summary>One page of the public channels.</summary>
public sealed record PublicChannelsOutcome(OpStatus Status, IReadOnlyList<PublicChannelSnapshot> Channels, bool HasMore);
