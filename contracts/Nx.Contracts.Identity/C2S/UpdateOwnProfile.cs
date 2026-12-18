// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Updates the authenticated member's own profile information and S3-backed avatar/cover object references.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateOwnProfile : PacketBase<UpdateOwnProfile>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpdateOwnProfile;

    /// <summary>Updated display name.</summary>
    [SerializeOrder(0)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Updated business description or bio.</summary>
    [SerializeOrder(1)]
    public string BioDescription { get; set; } = string.Empty;

    /// <summary>Updated gender.</summary>
    [SerializeOrder(2)]
    public MemberGender Gender { get; set; }

    /// <summary>Day of birth (<c>1..31</c>) or <c>0</c> if unset.</summary>
    [SerializeOrder(3)]
    public byte BirthDay { get; set; }

    /// <summary>Month of birth (<c>1..12</c>) or <c>0</c> if unset.</summary>
    [SerializeOrder(4)]
    public byte BirthMonth { get; set; }

    /// <summary>Year of birth or <c>0</c> if unset.</summary>
    [SerializeOrder(5)]
    public short BirthYear { get; set; }

    /// <summary>Updated phone number.</summary>
    [SerializeOrder(6)]
    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Committed S3 avatar object identifier, or <see cref="Guid.Empty"/> to clear.</summary>
    [SerializeOrder(7)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>Committed S3 cover image object identifier, or <see cref="Guid.Empty"/> to clear.</summary>
    [SerializeOrder(8)]
    public Guid CoverObjectId { get; set; }
}
