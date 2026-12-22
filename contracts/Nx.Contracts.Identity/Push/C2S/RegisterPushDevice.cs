// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Push.C2S;

/// <summary>
/// Authenticated request registering the caller's push token for the current device session.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RegisterPushDevice : PacketBase<RegisterPushDevice>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Token"/>; must equal <c>PushDeviceService.MaxTokenLength</c>.</summary>
    public const int MaxToken = 4096;

    /// <summary>Wire-level bound for <see cref="AppId"/>; must equal <c>PushDeviceService.MaxAppIdLength</c>.</summary>
    public const int MaxAppId = 200;

    /// <summary>Wire-level bound for <see cref="Locale"/>; must equal a fixed product bound (no service limit).</summary>
    public const int MaxLocale = 16;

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

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Token, MaxToken))
        {
            failureReason = "Token exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.AppId, MaxAppId))
        {
            failureReason = "AppId exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Locale, MaxLocale))
        {
            failureReason = "Locale exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
