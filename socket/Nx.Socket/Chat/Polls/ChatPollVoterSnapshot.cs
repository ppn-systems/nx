// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Polls;

/// <summary>One member who voted.</summary>
/// <param name="MemberId">Voter.</param>
/// <param name="DisplayName">Display name, empty when erased.</param>
/// <param name="Erased">Whether the member's personal data was erased.</param>
public sealed record ChatPollVoterSnapshot(Guid MemberId, string DisplayName, bool Erased);
