// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Folds the source contacts into the target contact of the same organization. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MergeContacts : PacketBase<MergeContacts>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.MergeContacts;

    /// <summary>Surviving contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetContactId { get; set; }

    /// <summary>Contacts folded into the survivor (at most ten).</summary>
    [SerializeOrder(1)]
    public Guid[] SourceContactIds { get; set; } = [];
}
