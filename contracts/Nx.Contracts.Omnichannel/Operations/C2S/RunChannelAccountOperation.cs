// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Operations.C2S;

/// <summary>Queues an account-level channel operation on a connected channel account.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RunChannelAccountOperation : PacketBase<RunChannelAccountOperation>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="TargetId"/>.</summary>
    public const int MaxTargetId = 128;

    /// <summary>Wire-level bound for <see cref="SecondaryValue"/>.</summary>
    public const int MaxSecondaryValue = 256;

    /// <summary>Wire-level bound for <see cref="TextValue"/>.</summary>
    public const int MaxTextValue = 2000;

    /// <summary>Wire-level bound for <see cref="Items"/>.</summary>
    public const int MaxItems = 100;

    /// <summary>Wire-level bound for each item in <see cref="Items"/>.</summary>
    public const int MaxItemsItemLength = 256;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RunChannelAccountOperation;

    /// <summary>Target channel account id.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Operation kind to execute.</summary>
    [SerializeOrder(1)]
    public ChannelAccountOperationKind Kind { get; set; }

    /// <summary>Primary provider target id (avatar id, label id, quick message id, or device id).</summary>
    [SerializeOrder(2)]
    public string TargetId { get; set; } = string.Empty;

    /// <summary>Secondary provider identifier or setting key.</summary>
    [SerializeOrder(3)]
    public string SecondaryValue { get; set; } = string.Empty;

    /// <summary>Text argument (display name, bio, keyword, or message).</summary>
    [SerializeOrder(4)]
    public string TextValue { get; set; } = string.Empty;

    /// <summary>Numeric argument.</summary>
    [SerializeOrder(5)]
    public long NumberValue { get; set; }

    /// <summary>Boolean argument.</summary>
    [SerializeOrder(6)]
    public bool FlagValue { get; set; }

    /// <summary>Optional uploaded media object id (for avatar changes).</summary>
    [SerializeOrder(7)]
    public Guid AttachmentObjectId { get; set; }

    /// <summary>Optional string list argument.</summary>
    [SerializeOrder(8)]
    public string[] Items { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.TargetId, MaxTargetId)
            || !WireBounds.Within(this.SecondaryValue, MaxSecondaryValue)
            || !WireBounds.Within(this.TextValue, MaxTextValue)
            || !WireBounds.Within(this.Items, MaxItems)
            || !Array.TrueForAll(this.Items, static item => WireBounds.Within(item, MaxItemsItemLength)))
        {
            failureReason = "Account operation field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
