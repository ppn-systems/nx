// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Storage;

/// <summary>Handles the deletion of files (<c>0x6016</c>). FileDeletionService decides who may do what.</summary>
[PacketHandler("Nx.Storage.Deletion")]
public sealed class FileDeletionHandlers
{
    private readonly IFileDeletionService _service;
    private readonly ConnectionRegistry _registry;

    internal FileDeletionHandlers(IFileDeletionService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6016</c>. Deletes files of chat messages; their text stays.</summary>
    [PacketOpcode(StorageOpCode.DeleteLibraryFiles)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(1, 3)]
    [PacketTimeout(8_000)]
    // No [RequirePermission] on the typed reply: a denial there is answered with MutationResult; FileDeletionService
    // enforces both rights and answers with the typed reply.
    [PermissionCheckedByService(Permissions.ComplianceFileRead, Permissions.ComplianceFileDelete)]
    public ValueTask HandleDeleteLibraryFilesAsync(IPacketContext<DeleteLibraryFiles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<DeleteLibraryFiles, DeleteLibraryFilesReply, (IFileDeletionService Service, Guid[] ObjectIds, bool WithCopies), FileDeletionOutcome>(
            context,
            _registry,
            LibraryWireMapper.ToDeletionRequest(_service, context.Packet),
            static (rc, state, ct) => state.Service.DeleteAsync(rc, state.ObjectIds, state.WithCopies, ct),
            static (reply, outcome) => LibraryWireMapper.Fill(reply, outcome),
            static (reply, _) => LibraryWireMapper.Fill(reply, FileDeletionOutcome.Refused(OpStatus.Unauthorized)));
    }
}
