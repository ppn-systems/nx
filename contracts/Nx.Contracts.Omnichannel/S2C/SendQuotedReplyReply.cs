// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.SendQuotedReply"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendQuotedReplyReply : PacketBase<SendQuotedReplyReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendQuotedReplyReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Committed message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Committed conversation sequence.</summary>
    [SerializeOrder(2)]
    public long Seq { get; set; }

    /// <summary>Creation time in Unix milliseconds.</summary>
    [SerializeOrder(3)]
    public long CreatedAtUnixMs { get; set; }
}
