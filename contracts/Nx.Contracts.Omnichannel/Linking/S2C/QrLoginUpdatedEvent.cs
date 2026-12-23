// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Linking.S2C;

/// <summary>
/// Unsolicited server push reporting QR login progress.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QrLoginUpdatedEvent : PacketBase<QrLoginUpdatedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.QrLoginUpdatedEvent;

    /// <summary>Login attempt identifier.</summary>
    [SerializeOrder(0)]
    public Guid LoginId { get; set; }

    /// <summary>Login status.</summary>
    [SerializeOrder(1)]
    public QrLoginStatus Status { get; set; }

    /// <summary>Base64 PNG of the QR code, or empty.</summary>
    [SerializeOrder(2)]
    public string QrImagePngBase64 { get; set; } = string.Empty;

    /// <summary>QR expiry in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(3)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Resulting channel account once connected, else <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(4)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Account display name once connected, else empty.</summary>
    [SerializeOrder(5)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether the login failed because the egress proxy could not be used.</summary>
    [SerializeOrder(6)]
    public bool ProxyUnavailable { get; set; }
}
