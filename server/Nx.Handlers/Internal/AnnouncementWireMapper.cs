// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Abstractions.Identity;
using Nx.Contracts.Identity.Announcements;
using Nx.Domain.Identity;

namespace Nx.Handlers.Internal;

internal static class AnnouncementWireMapper
{
    public static AnnouncementWire[] ToWire(IReadOnlyList<MemberAnnouncement> rows)
    {
        AnnouncementWire[] wire = new AnnouncementWire[rows.Count];
        for (int i = 0; i < wire.Length; i++)
        {
            MemberAnnouncement row = rows[i];
            wire[i] = new AnnouncementWire
            {
                AnnouncementId = row.Id,
                Title = row.Content.Title,
                Body = row.Content.Body,
                Level = row.Content.Level,
                StartsAtUnixMs = row.Content.StartsAt.ToUnixTimeMilliseconds(),
                EndsAtUnixMs = row.Content.EndsAt.ToUnixTimeMilliseconds(),
                Dismissed = row.Dismissed,
            };
        }

        return wire;
    }

    public static AdminAnnouncementWire[] ToWire(ManagedAnnouncementPage page)
    {
        AdminAnnouncementWire[] wire = new AdminAnnouncementWire[page.Announcements.Count];
        for (int i = 0; i < wire.Length; i++)
        {
            ManagedAnnouncement row = page.Announcements[i];
            wire[i] = new AdminAnnouncementWire
            {
                AnnouncementId = row.Id,
                Title = row.Content.Title,
                Body = row.Content.Body,
                Level = row.Content.Level,
                StartsAtUnixMs = row.Content.StartsAt.ToUnixTimeMilliseconds(),
                EndsAtUnixMs = row.Content.EndsAt.ToUnixTimeMilliseconds(),
                State = row.StateAt(page.ReadAt),
                AuthorMemberId = row.AuthorMemberId.Value,
                AuthorName = row.AuthorName,
                AuthorErased = row.AuthorErased,
                ConfirmedCount = row.ConfirmedCount,
                UpdatedAtUnixMs = row.UpdatedAt.ToUnixTimeMilliseconds(),
            };
        }

        return wire;
    }
}
