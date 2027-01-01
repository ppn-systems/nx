// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;

namespace Nx.Socket.Identity.Members;

/// <summary>
/// Immutable client snapshot of a member's profile.
/// </summary>
public sealed record MemberProfileSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    string PhoneNumber,
    string BioDescription,
    MemberGender Gender,
    byte BirthDay,
    byte BirthMonth,
    short BirthYear,
    Guid AvatarObjectId,
    Guid CoverObjectId);
