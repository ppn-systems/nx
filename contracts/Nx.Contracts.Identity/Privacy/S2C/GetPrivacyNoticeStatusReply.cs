// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Privacy.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetPrivacyNoticeStatus"/>. Carries versions and a timestamp only (no notice text).
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetPrivacyNoticeStatusReply : PacketBase<GetPrivacyNoticeStatusReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetPrivacyNoticeStatusReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The notice version this server currently requires.</summary>
    [SerializeOrder(1)]
    public int CurrentVersion { get; set; }

    /// <summary>The caller's latest acknowledged version; <c>0</c> when never acknowledged.</summary>
    [SerializeOrder(2)]
    public int AcknowledgedVersion { get; set; }

    /// <summary>When the latest acknowledgement was recorded (Unix milliseconds); <c>0</c> when never.</summary>
    [SerializeOrder(3)]
    public long AcknowledgedAtUnixMs { get; set; }
}
