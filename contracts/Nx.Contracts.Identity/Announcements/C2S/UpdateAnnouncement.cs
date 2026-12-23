// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Announcements.C2S;

/// <summary>Request correcting a planned announcement. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateAnnouncement : PacketBase<UpdateAnnouncement>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Title"/>: the service limit plus <c>WireBounds.TextSlack</c>.</summary>
    public const int MaxTitle = 120 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Body"/>: the service limit plus <c>WireBounds.TextSlack</c>.</summary>
    public const int MaxBody = 2000 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpdateAnnouncement;

    /// <summary>The planned announcement to correct.</summary>
    [SerializeOrder(0)]
    public Guid AnnouncementId { get; set; }

    /// <summary>Title, 1 to 120 characters.</summary>
    [SerializeOrder(1)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Plain text, up to 2,000 characters.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Level of the announcement.</summary>
    [SerializeOrder(3)]
    public AnnouncementLevel Level { get; set; }

    /// <summary>Start, Unix milliseconds; 0 means now.</summary>
    [SerializeOrder(4)]
    public long StartsAtUnixMs { get; set; }

    /// <summary>End, Unix milliseconds.</summary>
    [SerializeOrder(5)]
    public long EndsAtUnixMs { get; set; }

    /// <summary>The <c>UpdatedAtUnixMs</c> of the announcement as it was read; a different stored value answers <c>Stale</c>.</summary>
    [SerializeOrder(6)]
    public long SeenUpdatedAtUnixMs { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        failureReason = !WireBounds.Within(this.Title, MaxTitle)
            ? "Title exceeds the wire bound."
            : !WireBounds.Within(this.Body, MaxBody) ? "Body exceeds the wire bound." : null;
        return failureReason is null;
    }
}
