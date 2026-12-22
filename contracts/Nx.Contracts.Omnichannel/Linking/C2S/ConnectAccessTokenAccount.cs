// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Linking.C2S;

/// <summary>
/// Connects an account of a platform linked by access token, or replaces the token and name of an existing one.
/// Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConnectAccessTokenAccount : PacketBase<ConnectAccessTokenAccount>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="ExternalAccountId"/>; must equal <c>AccessTokenCredentials.MaxExternalAccountIdLength</c>.</summary>
    public const int MaxExternalAccountId = 32;

    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>AccessTokenCredentials.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="AccessToken"/>; must equal <c>AccessTokenCredentials.MaxTokenLength</c>.</summary>
    public const int MaxAccessToken = 512;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ConnectAccessTokenAccount;

    /// <summary><see cref="Guid.Empty"/> connects by external account id; a non-empty value updates that account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Platform of the account; it must be linked by access token.</summary>
    [SerializeOrder(1)]
    public ChannelKind Kind { get; set; }

    /// <summary>The provider's own id of the account (a Page id); may be empty when <see cref="ChannelAccountId"/> is set.</summary>
    [SerializeOrder(2)]
    public string ExternalAccountId { get; set; } = string.Empty;

    /// <summary>Display name shown for the channel account.</summary>
    [SerializeOrder(3)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Write-only secret, sent only over the encrypted Nalix channel; never echoed in any reply, event, log or audit entry.</summary>
    [SerializeOrder(4)]
    public string AccessToken { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ExternalAccountId, MaxExternalAccountId))
        {
            failureReason = "ExternalAccountId exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.AccessToken, MaxAccessToken))
        {
            failureReason = "AccessToken exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
