// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Persistence.Storage;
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

/// <summary>Handles the file library (<c>0x6010</c>–<c>0x6015</c>). FileLibraryService decides who may do what.</summary>
[PacketHandler("Nx.Storage.Library")]
public sealed class FileLibraryHandlers
{
    private static readonly LibraryFiguresOutcome s_unauthorizedFigures = new(OpStatus.Unauthorized, null, default);

    private readonly IFileLibraryService _service;
    private readonly ConnectionRegistry _registry;

    internal FileLibraryHandlers(IFileLibraryService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6010</c>. Lists a page of the files the organization keeps.</summary>
    [PacketOpcode(StorageOpCode.ListLibraryFiles)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(2, 5)]
    [PacketTimeout(5_000)]
    // No [RequirePermission] on the typed replies: a denial there is answered with MutationResult; FileLibraryService
    // enforces compliance.file.read and answers with the typed reply.
    [PermissionCheckedByService(Permissions.ComplianceFileRead)]
    public ValueTask HandleListLibraryFilesAsync(IPacketContext<ListLibraryFiles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListLibraryFiles, ListLibraryFilesReply, (IFileLibraryService Service, LibraryListFilter Filter), LibraryListOutcome>(
            context,
            _registry,
            (_service, LibraryWireMapper.ToFilter(context.Packet)),
            static (rc, state, ct) => state.Service.ListAsync(rc, state.Filter, ct),
            static (reply, outcome) => LibraryWireMapper.Fill(reply, outcome),
            static (reply, _) => LibraryWireMapper.Fill(reply, LibraryListOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x6012</c>. Reads the figures of the file library.</summary>
    [PacketOpcode(StorageOpCode.RequestLibraryFigures)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(1, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.ComplianceFileRead)]
    public ValueTask HandleRequestLibraryFiguresAsync(IPacketContext<RequestLibraryFigures> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestLibraryFigures, RequestLibraryFiguresReply, IFileLibraryService, LibraryFiguresOutcome>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetFiguresAsync(rc, ct),
            static (reply, outcome) => LibraryWireMapper.Fill(reply, outcome),
            static (reply, _) => LibraryWireMapper.Fill(reply, s_unauthorizedFigures));
    }

    /// <summary>Opcode <c>0x6014</c>. Gives links to files.</summary>
    [PacketOpcode(StorageOpCode.RequestLibraryLinks)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(2, 5)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.ComplianceFileRead)]
    public ValueTask HandleRequestLibraryLinksAsync(IPacketContext<RequestLibraryLinks> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestLibraryLinks, RequestLibraryLinksReply, (IFileLibraryService Service, Guid[] ObjectIds, LibraryLinkIntent Intent), LibraryLinksOutcome>(
            context,
            _registry,
            LibraryWireMapper.ToLinkRequest(_service, context.Packet),
            static (rc, state, ct) => state.Service.IssueLinksAsync(rc, state.ObjectIds, state.Intent, ct),
            static (reply, outcome) => LibraryWireMapper.Fill(reply, outcome),
            static (reply, _) => LibraryWireMapper.Fill(reply, LibraryLinksOutcome.Refused(OpStatus.Unauthorized)));
    }
}
