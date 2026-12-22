// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Messages.S2C;

/// <summary>
/// Reply to <see cref="C2S.SendChannelMessage"/> and <see cref="C2S.AddInternalNote"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendChannelMessageReply : PacketBase<SendChannelMessageReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendChannelMessageReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Committed message or note identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Committed conversation sequence.</summary>
    [SerializeOrder(2)]
    public long Seq { get; set; }

    /// <summary>Creation time in Unix milliseconds.</summary>
    [SerializeOrder(3)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Whether the send was refused because the platform's reply window is closed; nothing was stored.</summary>
    [SerializeOrder(4)]
    public bool ReplyWindowClosed { get; set; }
}
