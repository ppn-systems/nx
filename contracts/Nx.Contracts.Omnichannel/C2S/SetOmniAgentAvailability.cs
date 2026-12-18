// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Sets an agent receive status. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOmniAgentAvailability : PacketBase<SetOmniAgentAvailability>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetOmniAgentAvailability;

    /// <summary>Target member; <see cref="Guid.Empty"/> means the caller.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>New status.</summary>
    [SerializeOrder(1)]
    public OmniAgentAvailability Availability { get; set; }
}
