// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.UI.Core.Models;

/// <summary>
/// Participant directory entry for mention autocomplete and room member lists.
/// </summary>
public sealed record ConversationMemberItem
{
    /// <summary>Member identifier.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Role label (e.g. <c>Chủ phòng</c>, <c>Điều phối</c>, <c>Thành viên</c>).</summary>
    public string RoleLabel { get; init; } = string.Empty;

    /// <summary>Room member role.</summary>
    public RoomMemberRole Role { get; init; } = RoomMemberRole.Member;

    /// <summary>Whether the member is currently active/online.</summary>
    public bool IsOnline { get; init; }

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }

    /// <summary>S3-backed avatar object identifier.</summary>
    public Guid AvatarObjectId { get; init; }

    /// <summary>Cached avatar image bytes, if available.</summary>
    public byte[]? AvatarBytes { get; init; }
}
