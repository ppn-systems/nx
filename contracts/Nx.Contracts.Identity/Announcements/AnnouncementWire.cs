// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Announcements;

/// <summary>An active announcement as a member sees it.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AnnouncementWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static AnnouncementWire Create() => new();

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

    /// <summary>Whether this member already closed or confirmed it.</summary>
    [SerializeOrder(6)]
    public bool Dismissed { get; set; }
}
