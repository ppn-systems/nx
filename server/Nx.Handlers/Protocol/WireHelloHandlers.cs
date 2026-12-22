// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Protocol;

/// <summary>
/// Handles the initial <see cref="WireHello"/> protocol-version check before any authentication or chat command.
/// </summary>
[PacketHandler("Nx.Protocol")]
public sealed class WireHelloHandlers
{
    private readonly ConnectionRegistry _registry;

    internal WireHelloHandlers(ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>
    /// Opcode <c>0x7F01</c>. Validates exact equality with <see cref="WireProtocol.Version"/> and opens the protocol gate.
    /// </summary>
    /// <param name="context">The inbound packet context.</param>
    [PacketOpcode(SharedOpCode.WireHello)]
    [PacketPermission(PermissionLevel.NONE)]
    [PacketEncryption(true)]
    [PacketRateLimit(120, 60)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleWireHelloAsync(IPacketContext<WireHello> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        ushort clientVersion = context.Packet.ProtocolVersion;

        if (_registry.HasNegotiated(connection.ConnectionId))
        {
            await SendReplyAsync(sender, WireHelloStatus.AlreadyNegotiated, ct).ConfigureAwait(false);
            return;
        }

        if (clientVersion != WireProtocol.Version)
        {
            await SendReplyAsync(sender, WireHelloStatus.VersionMismatch, ct).ConfigureAwait(false);
            connection.Disconnect("wire protocol version mismatch");
            return;
        }

        // Reset coarse level and user id so a resumed transport connection never bypasses explicit authentication.
        connection.Level = PermissionLevel.ESTABLISHED;
        connection.UserId = string.Empty;
        _ = _registry.TryMarkNegotiated(connection);

        await SendReplyAsync(sender, WireHelloStatus.Ok, ct).ConfigureAwait(false);
    }

    private static ValueTask SendReplyAsync(IPacketSender sender, WireHelloStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<WireHelloReply, WireHelloStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.RequiredVersion = WireProtocol.Version;
            },
            ct);
}
