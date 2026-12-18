// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Signs in a pre-provisioned member using their organization slug, email, and password.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SignInWithPassword : PacketBase<SignInWithPassword>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SignInWithPassword;

    /// <summary>Target organization slug.</summary>
    [SerializeOrder(0)]
    public string OrganizationSlug { get; set; } = string.Empty;

    /// <summary>Member email address.</summary>
    [SerializeOrder(1)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Plaintext password (sent exclusively over an X25519 + AEAD encrypted Nalix channel).</summary>
    [SerializeOrder(2)]
    public string Password { get; set; } = string.Empty;

    /// <summary>Client-generated persistent device identifier.</summary>
    [SerializeOrder(3)]
    public Guid DeviceId { get; set; }

    /// <summary>Human-readable device label.</summary>
    [SerializeOrder(4)]
    public string DeviceName { get; set; } = string.Empty;
}
