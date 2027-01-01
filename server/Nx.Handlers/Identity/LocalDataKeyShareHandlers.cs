// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles the caller's local data key share (<c>0x105E</c>). A member who must change the password is refused by
/// <c>OrganizationScopeMiddleware</c>, and the service asks the database again.
/// </summary>
[PacketHandler("Nx.Identity.LocalDataKeyShare")]
public sealed class LocalDataKeyShareHandlers
{
    private readonly ILocalDataKeyShareService _service;
    private readonly ConnectionRegistry _registry;

    internal LocalDataKeyShareHandlers(ILocalDataKeyShareService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x105E</c>. Returns the value of the member of the session.</summary>
    [PacketOpcode(IdentityOpCode.GetLocalDataKeyShare)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleGetLocalDataKeyShareAsync(IPacketContext<GetLocalDataKeyShare> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        (OpStatus Status, byte[] KeyShare) result = (OpStatus.Unauthorized, []);
        if (_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            result = await _service.GetOrCreateAsync(rc, ct).ConfigureAwait(false);
        }

        try
        {
            await PacketReplies.ReplyAsync<GetLocalDataKeyShareReply, (OpStatus Status, byte[] KeyShare)>(
                context.Sender,
                result,
                static (reply, res) =>
                {
                    reply.Status = res.Status;
                    reply.KeyShare = res.KeyShare;
                },
                ct).ConfigureAwait(false);
        }
        finally
        {
            MemorySecurity.ZeroMemory(result.KeyShare);
        }
    }
}
