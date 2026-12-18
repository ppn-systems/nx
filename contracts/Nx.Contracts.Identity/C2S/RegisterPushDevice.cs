// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Authenticated request registering the caller's push token for the current device session.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RegisterPushDevice : PacketBase<RegisterPushDevice>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.RegisterPushDevice;

    /// <summary>Delivery provider of <see cref="Token"/>.</summary>
    [SerializeOrder(0)]
    public PushDeviceProvider Provider { get; set; }

    /// <summary>Client platform.</summary>
    [SerializeOrder(1)]
    public PushDevicePlatform Platform { get; set; }

    /// <summary>Provider token (FCM/APNs) or WNS channel URI.</summary>
    [SerializeOrder(2)]
    public string Token { get; set; } = string.Empty;

    /// <summary>Client application identifier (bundle id or package name).</summary>
    [SerializeOrder(3)]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Device locale (<c>vi-VN</c> or <c>en-US</c>).</summary>
    [SerializeOrder(4)]
    public string Locale { get; set; } = "vi-VN";
}
