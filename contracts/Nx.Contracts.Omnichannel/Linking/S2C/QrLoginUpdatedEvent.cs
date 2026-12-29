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

    /// <summary>Account display name once connected, else empty.</summary>
    [SerializeOrder(4)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Why the login failed; <see cref="QrLoginFailure.None"/> while it runs or when nothing more is known.</summary>
    [SerializeOrder(5)]
    public QrLoginFailure Failure { get; set; }
}
