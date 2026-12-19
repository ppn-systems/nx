// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles the caller's own privacy-notice status (<c>0x103C</c>) and acknowledgement (<c>0x103E</c>).
/// Open to every authenticated member, including one who still must change a temporary password.
/// </summary>
[PacketHandler("Nx.Identity.PrivacyNotice")]
public sealed class PrivacyNoticeHandlers
{
    private readonly IPrivacyNoticeService _service;
    private readonly ConnectionRegistry _registry;

    internal PrivacyNoticeHandlers(IPrivacyNoticeService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x103C</c>. Returns the notice versions and the caller's own latest acknowledgement.</summary>
    [PacketOpcode(IdentityOpCode.GetPrivacyNoticeStatus)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleGetPrivacyNoticeStatusAsync(IPacketContext<GetPrivacyNoticeStatus> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendReplyAsync(sender, OpStatus.Unauthorized, 0, 0, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, PrivacyAckRecord? latest) = await _service.GetStatusAsync(rc, ct).ConfigureAwait(false);
        await SendReplyAsync(
            sender,
            status,
            latest?.Version ?? 0,
            latest is null ? 0 : latest.AcknowledgedAt.ToUnixTimeMilliseconds(),
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x103E</c>. Records the caller's acknowledgement of the current notice version.</summary>
    [PacketOpcode(IdentityOpCode.AcknowledgePrivacyNotice)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleAcknowledgePrivacyNoticeAsync(IPacketContext<AcknowledgePrivacyNotice> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        int version = context.Packet.Version;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, version),
            static (rc, state, ct) => state._service.AcknowledgeAsync(rc, state.version, ct));
    }

    private static ValueTask SendReplyAsync(
        IPacketSender sender,
        OpStatus status,
        int acknowledgedVersion,
        long acknowledgedAtUnixMs,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<GetPrivacyNoticeStatusReply, (OpStatus Status, int Acknowledged, long AtMs)>(
            sender,
            (status, acknowledgedVersion, acknowledgedAtUnixMs),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.CurrentVersion = state.Status == OpStatus.Ok ? PrivacyNoticePolicy.CurrentVersion : 0;
                reply.AcknowledgedVersion = state.Acknowledged;
                reply.AcknowledgedAtUnixMs = state.AtMs;
            },
            ct);
}
