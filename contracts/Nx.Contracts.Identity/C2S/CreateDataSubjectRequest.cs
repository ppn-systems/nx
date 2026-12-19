// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request creating a member export, a member erasure or a customer-contact erasure.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateDataSubjectRequest : PacketBase<CreateDataSubjectRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.CreateDataSubjectRequest;

    /// <summary>Request kind.</summary>
    [SerializeOrder(0)]
    public DataSubjectRequestKind Kind { get; set; }

    /// <summary>Subject member (kinds 1 and 2), otherwise empty.</summary>
    [SerializeOrder(1)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Subject customer contact (kind 3), otherwise empty.</summary>
    [SerializeOrder(2)]
    public Guid TargetContactId { get; set; }

    /// <summary>Typed confirmation for erasure kinds (empty for export); never stored or logged.</summary>
    [SerializeOrder(3)]
    public string Confirmation { get; set; } = string.Empty;
}
