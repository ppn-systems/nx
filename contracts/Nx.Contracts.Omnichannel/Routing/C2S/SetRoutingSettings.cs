// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Routing.C2S;

/// <summary>
/// Replaces routing settings of a channel account. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoutingSettings : PacketBase<SetRoutingSettings>, IPacketStaticOpcode, IPacketValidatable
{

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetRoutingSettings;

    /// <summary>New settings.</summary>
    [SerializeOrder(0)]
    public RoutingSettingsWire Settings { get; set; } = new();

    /// <summary>Restart the distribution cycle with the new weights.</summary>
    [SerializeOrder(1)]
    public bool ApplyNewWeightsNow { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.Settings is null || !this.Settings.IsWithinBounds())
        {
            failureReason = "Settings exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
