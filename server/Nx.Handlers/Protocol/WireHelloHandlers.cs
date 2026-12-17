using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Common.C2S;
using Nx.Contracts.Common.S2C;
using Nx.Handlers.Session;

namespace Nx.Handlers.Protocol;

/// <summary>
/// Handles the initial <see cref="WireHello"/> protocol-version check before any authentication or chat command.
/// </summary>
[PacketHandler("Nx.Protocol")]
public sealed class WireHelloHandlers
{
    /// <summary>
    /// Opcode <c>0x7F01</c>. Validates exact equality with <see cref="WireProtocol.Version"/> and opens the protocol gate.
    /// </summary>
    /// <param name="context">The inbound packet context.</param>
    [PacketOpcode(SharedOpCode.WireHello)]
    [PacketPermission(PermissionLevel.NONE)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 5)]
    [PacketTimeout(5_000)]
    public static async ValueTask HandleWireHelloAsync(IPacketContext<WireHello> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        ushort clientVersion = context.Packet.ProtocolVersion;
        ClientPlatform platform = context.Packet.Platform;
        string build = context.Packet.Build;

        if (WireProtocolSession.HasNegotiated(connection))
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

        WireProtocolSession.Write(connection, platform, build);
        await SendReplyAsync(sender, WireHelloStatus.Ok, ct).ConfigureAwait(false);
    }

    private static ValueTask SendReplyAsync(IPacketSender sender, WireHelloStatus status, CancellationToken ct)
    {
        PacketScope<WireHelloReply> lease = PacketFactory<WireHelloReply>.Acquire();
        try
        {
            WireHelloReply reply = lease.Value;
            reply.Status = status;
            reply.RequiredVersion = WireProtocol.Version;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }
}
