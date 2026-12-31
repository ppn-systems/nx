// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Members.C2S;

/// <summary>Requests the picture ids of members of the caller's organization, at most <see cref="MaxMemberIds"/> at once.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetMemberPictures : PacketBase<GetMemberPictures>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most members of one request.</summary>
    public const int MaxMemberIds = 100;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetMemberPictures;

    /// <summary>Members asked about.</summary>
    [SerializeOrder(0)]
    public Guid[] MemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.MemberIds is null || this.MemberIds.Length > MaxMemberIds)
        {
            failureReason = "MemberIds exceeds the per-request cap.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
