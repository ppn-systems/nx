// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Operations.C2S;

/// <summary>Queues a workspace-level channel operation for a conversation or connected account.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RunChannelWorkspaceOperation : PacketBase<RunChannelWorkspaceOperation>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="TargetId"/>.</summary>
    public const int MaxTargetId = 128;

    /// <summary>Wire-level bound for <see cref="SecondaryValue"/>.</summary>
    public const int MaxSecondaryValue = 256;

    /// <summary>Wire-level bound for <see cref="TextValue"/>.</summary>
    public const int MaxTextValue = 4000;

    /// <summary>Wire-level bound for <see cref="Items"/>.</summary>
    public const int MaxItems = 100;

    /// <summary>Wire-level bound for each item in <see cref="Items"/>.</summary>
    public const int MaxItemsItemLength = 256;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RunChannelWorkspaceOperation;

    /// <summary>Target omnichannel conversation id, or <see cref="Guid.Empty"/> for account-scoped workspace lookups.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Target channel account id when <see cref="ConversationId"/> is empty.</summary>
    [SerializeOrder(1)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Target internal message id when the operation references a message, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(2)]
    public Guid MessageId { get; set; }

    /// <summary>Operation kind to execute.</summary>
    [SerializeOrder(3)]
    public ChannelWorkspaceOperationKind Kind { get; set; }

    /// <summary>Primary provider target id.</summary>
    [SerializeOrder(4)]
    public string TargetId { get; set; } = string.Empty;

    /// <summary>Secondary provider target id or value.</summary>
    [SerializeOrder(5)]
    public string SecondaryValue { get; set; } = string.Empty;

    /// <summary>Primary text argument.</summary>
    [SerializeOrder(6)]
    public string TextValue { get; set; } = string.Empty;

    /// <summary>Primary numeric argument.</summary>
    [SerializeOrder(7)]
    public long NumberValue { get; set; }

    /// <summary>Secondary numeric argument.</summary>
    [SerializeOrder(8)]
    public long SecondNumberValue { get; set; }

    /// <summary>Boolean argument.</summary>
    [SerializeOrder(9)]
    public bool FlagValue { get; set; }

    /// <summary>Optional uploaded media object id.</summary>
    [SerializeOrder(10)]
    public Guid AttachmentObjectId { get; set; }

    /// <summary>List of string arguments or target ids.</summary>
    [SerializeOrder(11)]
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
            failureReason = "Workspace operation field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
