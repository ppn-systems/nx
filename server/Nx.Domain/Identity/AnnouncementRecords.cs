// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Announcements;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>What an administrator wrote, after <see cref="AnnouncementPolicy"/> accepted it.</summary>
/// <param name="Title">Title, trimmed.</param>
/// <param name="Body">Plain text with <c>\n</c> line ends.</param>
/// <param name="Level">Level.</param>
/// <param name="StartsAt">Start, whole milliseconds.</param>
/// <param name="EndsAt">End, whole milliseconds.</param>
public sealed record AnnouncementDraft(string Title, string Body, AnnouncementLevel Level, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>An active announcement as one member sees it.</summary>
/// <param name="Id">Announcement identifier.</param>
/// <param name="Content">Title, text, level and times.</param>
/// <param name="Dismissed">Whether the member already closed or confirmed it.</param>
public sealed record MemberAnnouncement(Guid Id, AnnouncementDraft Content, bool Dismissed);

/// <summary>An announcement as an administrator of announcements sees it.</summary>
/// <param name="Id">Announcement identifier.</param>
/// <param name="Content">Title, text, level and times.</param>
/// <param name="WithdrawnAt">When it was withdrawn, or <see langword="null"/>.</param>
/// <param name="AuthorMemberId">Who wrote it.</param>
/// <param name="AuthorName">The author's display name; empty when erased.</param>
/// <param name="AuthorErased">Whether the author's personal data was erased.</param>
/// <param name="ConfirmedCount">Members who closed or confirmed it.</param>
/// <param name="UpdatedAt">When it was last written; a correction names the value it was made from.</param>
public sealed record ManagedAnnouncement(
    Guid Id,
    AnnouncementDraft Content,
    DateTimeOffset? WithdrawnAt,
    MemberId AuthorMemberId,
    string AuthorName,
    bool AuthorErased,
    int ConfirmedCount,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Where the announcement is in its life at <paramref name="now"/>.</summary>
    public AnnouncementState StateAt(DateTimeOffset now)
        => this.WithdrawnAt is not null ? AnnouncementState.Withdrawn
            : this.Content.EndsAt <= now ? AnnouncementState.Ended
            : this.Content.StartsAt > now ? AnnouncementState.Planned
            : AnnouncementState.Active;
}
