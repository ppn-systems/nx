// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Polls;

/// <summary>A pushed change of one poll.</summary>
/// <param name="RoomId">Room.</param>
/// <param name="MessageId">Message that asks the poll.</param>
/// <param name="Poll">The new state.</param>
public sealed record ChatPollPush(Guid RoomId, Guid MessageId, ChatPollSnapshot Poll);
