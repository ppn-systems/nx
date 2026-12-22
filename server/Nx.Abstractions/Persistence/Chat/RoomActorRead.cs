// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Members;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// What the caller room-access guard needs about one caller and one room, read together.
/// </summary>
/// <param name="CallerStatus">The caller's status; <see langword="null"/> when the caller does not exist in the organization.</param>
/// <param name="CallerDisplayName">The caller's display name; empty when the caller does not exist.</param>
/// <param name="Room">The room and the caller's membership; <see langword="null"/> when the room does not exist in the organization.</param>
/// <param name="ChatReceiptsEnabled">
/// The organization's chat-receipts setting when the same read returned it; <see langword="null"/> when the caller of the port must read it itself.
/// </param>
public sealed record RoomActorRead(
    MemberStatus? CallerStatus,
    string CallerDisplayName,
    RoomWithMembership? Room,
    bool? ChatReceiptsEnabled);
