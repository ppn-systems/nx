// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.QuickReplies.C2S;

/// <summary>
/// Deletes a quick reply template. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteQuickReplyTemplate : PacketBase<DeleteQuickReplyTemplate>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.DeleteQuickReplyTemplate;

    /// <summary>Quick reply identifier.</summary>
    [SerializeOrder(0)]
    public Guid QuickReplyId { get; set; }
}
