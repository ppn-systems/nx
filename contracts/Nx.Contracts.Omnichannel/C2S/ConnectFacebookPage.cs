// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Connects a Facebook Page as a channel account, or replaces the token and name of an existing one.
/// Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConnectFacebookPage : PacketBase<ConnectFacebookPage>, IPacketStaticOpcode
{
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
}
