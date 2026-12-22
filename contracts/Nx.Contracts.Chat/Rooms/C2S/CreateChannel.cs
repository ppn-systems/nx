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
/// Creates a public or private channel inside the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateChannel : PacketBase<CreateChannel>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>; must equal ChatDomainPolicy.MaxRoomNameLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 120 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Topic"/>; must equal ChatDomainPolicy.MaxRoomTopicLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxTopic = 500 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="InitialMemberIds"/>; must equal ChatDomainPolicy.MaxMemberIdsPerRequest.</summary>
    public const int MaxInitialMemberIds = 200;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.CreateChannel;

    /// <summary>Channel kind (<see cref="RoomKind.PublicChannel"/> or <see cref="RoomKind.PrivateChannel"/>).</summary>
    [SerializeOrder(0)]
    public RoomKind Kind { get; set; } = RoomKind.PublicChannel;

    /// <summary>Channel display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional channel topic.</summary>
    [SerializeOrder(2)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Initial posting policy for the channel.</summary>
    [SerializeOrder(3)]
    public RoomPostPolicy PostPolicy { get; set; }

    /// <summary>Initial member identifiers to add alongside the creator.</summary>
    [SerializeOrder(4)]
    public Guid[] InitialMemberIds { get; set; } = [];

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

        if (!WireBounds.Within(this.InitialMemberIds, MaxInitialMemberIds))
        {
            failureReason = "InitialMemberIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
