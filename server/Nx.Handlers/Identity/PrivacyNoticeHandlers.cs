// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Privacy.C2S;
using Nx.Contracts.Identity.Privacy.S2C;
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
    public ValueTask HandleGetPrivacyNoticeStatusAsync(IPacketContext<GetPrivacyNoticeStatus> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetPrivacyNoticeStatus, GetPrivacyNoticeStatusReply, IPrivacyNoticeService, (OpStatus Status, int Acknowledged, long AtMs)>(
            context,
            this._registry,
            this._service,
            static async (rc, service, ct) =>
            {
                (OpStatus status, PrivacyAckRecord? latest) = await service.GetStatusAsync(rc, ct).ConfigureAwait(false);
                return (
                    status,
                    latest?.Version ?? 0,
                    latest is null ? 0 : latest.AcknowledgedAt.ToUnixTimeMilliseconds());
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.CurrentVersion = res.Status == OpStatus.Ok ? PrivacyNoticePolicy.CurrentVersion : 0;
                reply.AcknowledgedVersion = res.Acknowledged;
                reply.AcknowledgedAtUnixMs = res.AtMs;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.CurrentVersion = 0;
                reply.AcknowledgedVersion = 0;
                reply.AcknowledgedAtUnixMs = 0;
            });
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

}
