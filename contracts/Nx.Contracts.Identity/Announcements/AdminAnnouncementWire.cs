// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Announcements;

/// <summary>An announcement as an administrator of announcements sees it.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AdminAnnouncementWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static AdminAnnouncementWire Create() => new();

    /// <summary>Announcement identifier.</summary>
    [SerializeOrder(0)]
    public Guid AnnouncementId { get; set; }

    /// <summary>Title, plain text.</summary>
    [SerializeOrder(1)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Text, plain text.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Level of the announcement.</summary>
    [SerializeOrder(3)]
    public AnnouncementLevel Level { get; set; }

    /// <summary>Start, Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long StartsAtUnixMs { get; set; }

    /// <summary>End, Unix milliseconds.</summary>
    [SerializeOrder(5)]
    public long EndsAtUnixMs { get; set; }

    /// <summary>Where it is in its life.</summary>
    [SerializeOrder(6)]
    public AnnouncementState State { get; set; }

    /// <summary>Member who wrote it.</summary>
    [SerializeOrder(7)]
    public Guid AuthorMemberId { get; set; }

    /// <summary>The author's display name; empty when the author was erased.</summary>
    [SerializeOrder(8)]
    public string AuthorName { get; set; } = string.Empty;

    /// <summary>Whether the author's personal data was erased.</summary>
    [SerializeOrder(9)]
    public bool AuthorErased { get; set; }

    /// <summary>Members who closed or confirmed it.</summary>
    [SerializeOrder(10)]
    public int ConfirmedCount { get; set; }

    /// <summary>When it was last written, Unix milliseconds; a correction sends it back.</summary>
    [SerializeOrder(11)]
    public long UpdatedAtUnixMs { get; set; }
}
