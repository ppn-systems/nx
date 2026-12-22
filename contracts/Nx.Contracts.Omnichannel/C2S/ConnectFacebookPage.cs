// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Connects a Facebook Page as a channel account, or replaces the token and name of an existing one.
/// Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConnectFacebookPage : PacketBase<ConnectFacebookPage>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="PageId"/>; must equal <c>FacebookPageCredentials.MaxPageIdLength</c>.</summary>
    public const int MaxPageId = 32;

    /// <summary>Wire-level bound for <see cref="DisplayName"/>; must equal <c>FacebookPageCredentials.MaxDisplayNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxDisplayName = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="PageAccessToken"/>; must equal <c>FacebookPageCredentials.MaxTokenLength</c>.</summary>
    public const int MaxPageAccessToken = 512;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ConnectFacebookPage;

    /// <summary><see cref="Guid.Empty"/> connects by Page id; a non-empty value updates that Facebook account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Facebook Page id (digits); may be empty when <see cref="ChannelAccountId"/> is set.</summary>
    [SerializeOrder(1)]
    public string PageId { get; set; } = string.Empty;

    /// <summary>Display name shown for the channel account.</summary>
    [SerializeOrder(2)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Write-only secret, sent only over the encrypted Nalix channel; never echoed in any reply, event, log or audit entry.</summary>
    [SerializeOrder(3)]
    public string PageAccessToken { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.PageId, MaxPageId))
        {
            failureReason = "PageId exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.DisplayName, MaxDisplayName))
        {
            failureReason = "DisplayName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.PageAccessToken, MaxPageAccessToken))
        {
            failureReason = "PageAccessToken exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
