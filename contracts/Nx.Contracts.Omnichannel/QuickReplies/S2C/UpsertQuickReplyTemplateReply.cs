// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.QuickReplies.S2C;

/// <summary>
/// Reply to <see cref="C2S.UpsertQuickReplyTemplate"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertQuickReplyTemplateReply : PacketBase<UpsertQuickReplyTemplateReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertQuickReplyTemplateReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Quick reply identifier.</summary>
    [SerializeOrder(1)]
    public Guid QuickReplyId { get; set; }
}
