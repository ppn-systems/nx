// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Privacy.C2S;

/// <summary>
/// Records that the caller read and accepted one privacy-notice version. Replies with the shared <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AcknowledgePrivacyNotice : PacketBase<AcknowledgePrivacyNotice>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.AcknowledgePrivacyNotice;

    /// <summary>The notice version the member was shown; must equal the server's current version.</summary>
    [SerializeOrder(0)]
    public int Version { get; set; }
}
