// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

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

    /// <summary>Whether the member is currently active/online.</summary>
    public bool IsOnline { get; init; }

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }
}
