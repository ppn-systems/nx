// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Workspace;

/// <summary>An announcement of the organization that is running now, as the signed-in member sees it.</summary>
/// <param name="AnnouncementId">The announcement.</param>
/// <param name="Title">The title.</param>
/// <param name="Body">The plain text.</param>
/// <param name="IsImportant">Whether the member confirms reading it instead of closing it.</param>
/// <param name="StartsAt">When it started.</param>
/// <param name="EndsAt">When it goes away.</param>
/// <param name="Dismissed">Whether this account has closed or confirmed it.</param>
public sealed record AnnouncementItem(
    Guid AnnouncementId,
    string Title,
    string Body,
    bool IsImportant,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool Dismissed);
