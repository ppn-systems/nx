// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Updates a group or channel's display name, topic, and S3-backed avatar object identifier.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateRoomProfile : PacketBase<UpdateRoomProfile>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>; must equal ChatDomainPolicy.MaxRoomNameLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 120 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Topic"/>; must equal ChatDomainPolicy.MaxRoomTopicLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxTopic = 500 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpdateRoomProfile;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Updated group/channel name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Updated group/channel topic.</summary>
    [SerializeOrder(2)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Committed S3 avatar object identifier, or <see cref="Guid.Empty"/> to leave unchanged or clear.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Topic, MaxTopic))
        {
            failureReason = "Topic exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
