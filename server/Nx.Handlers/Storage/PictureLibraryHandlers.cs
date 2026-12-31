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
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Storage;

/// <summary>Handles the picture library (<c>0x6010</c>–<c>0x6015</c>). PictureLibraryService decides who may do what.</summary>
[PacketHandler("Nx.Storage.Pictures")]
public sealed class PictureLibraryHandlers
{
    private static readonly PictureFiguresOutcome s_unauthorizedFigures = new(OpStatus.Unauthorized, null, default);

    private readonly IPictureLibraryService _service;
    private readonly ConnectionRegistry _registry;

    internal PictureLibraryHandlers(IPictureLibraryService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6010</c>. Lists a page of the pictures members sent.</summary>
    [PacketOpcode(StorageOpCode.ListPictures)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(2, 5)]
    [PacketTimeout(5_000)]
    // No [RequirePermission] on the typed replies: a denial there is answered with MutationResult; PictureLibraryService
    // enforces compliance.picture.read and answers with the typed reply.
    public ValueTask HandleListPicturesAsync(IPacketContext<ListPictures> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListPictures, ListPicturesReply, (IPictureLibraryService Service, PictureListFilter Filter), PictureListOutcome>(
            context,
            _registry,
            (_service, PictureWireMapper.ToFilter(context.Packet)),
            static (rc, state, ct) => state.Service.ListAsync(rc, state.Filter, ct),
            static (reply, outcome) => PictureWireMapper.Fill(reply, outcome),
            static (reply, _) => PictureWireMapper.Fill(reply, PictureListOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x6012</c>. Reads the figures of the pictures members sent.</summary>
    [PacketOpcode(StorageOpCode.RequestPictureFigures)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(1, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleRequestPictureFiguresAsync(IPacketContext<RequestPictureFigures> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestPictureFigures, RequestPictureFiguresReply, IPictureLibraryService, PictureFiguresOutcome>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetFiguresAsync(rc, ct),
            static (reply, outcome) => PictureWireMapper.Fill(reply, outcome),
            static (reply, _) => PictureWireMapper.Fill(reply, s_unauthorizedFigures));
    }

    /// <summary>Opcode <c>0x6014</c>. Gives links to pictures.</summary>
    [PacketOpcode(StorageOpCode.RequestPictureLinks)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(2, 5)]
    [PacketTimeout(5_000)]
    public ValueTask HandleRequestPictureLinksAsync(IPacketContext<RequestPictureLinks> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestPictureLinks, RequestPictureLinksReply, (IPictureLibraryService Service, Guid[] MessageIds, PictureLinkIntent Intent), PictureLinksOutcome>(
            context,
            _registry,
            PictureWireMapper.ToLinkRequest(_service, context.Packet),
            static (rc, state, ct) => state.Service.GetLinksAsync(rc, state.MessageIds, state.Intent, ct),
            static (reply, outcome) => PictureWireMapper.Fill(reply, outcome),
            static (reply, _) => PictureWireMapper.Fill(reply, PictureLinksOutcome.Refused(OpStatus.Unauthorized)));
    }
}
