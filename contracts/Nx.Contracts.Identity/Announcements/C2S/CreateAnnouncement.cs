// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Announcements.C2S;

/// <summary>Request creating an announcement. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateAnnouncement : PacketBase<CreateAnnouncement>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Title"/>: the service limit plus <c>WireBounds.TextSlack</c>.</summary>
    public const int MaxTitle = 120 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Body"/>: the service limit plus <c>WireBounds.TextSlack</c>.</summary>
    public const int MaxBody = 2000 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.CreateAnnouncement;

    /// <summary>Title, 1 to 120 characters.</summary>
    [SerializeOrder(0)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Plain text, up to 2,000 characters.</summary>
    [SerializeOrder(1)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Level of the announcement.</summary>
    [SerializeOrder(2)]
    public AnnouncementLevel Level { get; set; }

    /// <summary>Start, Unix milliseconds; 0 means now.</summary>
    [SerializeOrder(3)]
    public long StartsAtUnixMs { get; set; }

    /// <summary>End, Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long EndsAtUnixMs { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        failureReason = !WireBounds.Within(this.Title, MaxTitle)
            ? "Title exceeds the wire bound."
            : !WireBounds.Within(this.Body, MaxBody) ? "Body exceeds the wire bound." : null;
        return failureReason is null;
    }
}
