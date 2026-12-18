// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Replaces routing settings of a channel account. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOmniRoutingSettings : PacketBase<SetOmniRoutingSettings>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetOmniRoutingSettings;

    /// <summary>New settings.</summary>
    [SerializeOrder(0)]
    public OmniRoutingSettingsWire Settings { get; set; } = new();

    /// <summary>Restart the distribution cycle with the new weights.</summary>
    [SerializeOrder(1)]
    public bool ApplyNewWeightsNow { get; set; }
}
