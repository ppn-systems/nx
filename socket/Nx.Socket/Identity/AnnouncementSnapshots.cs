// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Announcements;

namespace Nx.Socket.Identity;

/// <summary>An active announcement as the signed-in member sees it.</summary>
public sealed record AnnouncementSnapshot(
    Guid AnnouncementId,
    string Title,
    string Body,
    AnnouncementLevel Level,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool Dismissed);

/// <summary>An announcement as its administrator sees it.</summary>
public sealed record ManagedAnnouncementSnapshot(
    Guid AnnouncementId,
    string Title,
    string Body,
    AnnouncementLevel Level,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    AnnouncementState State,
    Guid AuthorMemberId,
    string AuthorName,
    bool AuthorErased,
    int ConfirmedCount,
    DateTimeOffset UpdatedAt);

/// <summary>What an administrator wrote. A null start means now.</summary>
public sealed record AnnouncementText(
    string Title,
    string Body,
    AnnouncementLevel Level,
    DateTimeOffset? StartsAt,
    DateTimeOffset EndsAt);
