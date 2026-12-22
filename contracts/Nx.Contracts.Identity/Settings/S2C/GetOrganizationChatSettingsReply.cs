// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Settings.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetOrganizationChatSettings"/>. When <see cref="Status"/> is not <see cref="OpStatus.Ok"/>
/// <see cref="ChatReceiptsEnabled"/> is <c>false</c> and must be ignored.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetOrganizationChatSettingsReply : PacketBase<GetOrganizationChatSettingsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetOrganizationChatSettingsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether typing indicators and read receipts are shown in the organization.</summary>
    [SerializeOrder(1)]
    public bool ChatReceiptsEnabled { get; set; }
}
