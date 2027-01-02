// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>Handles the files of staff records (<c>0x10C0</c>–<c>0x10CF</c>). StaffFileService decides who may do what.</summary>
[PacketHandler("Nx.Identity.StaffFiles")]
public sealed class StaffFileHandlers
{
    private static readonly RequestObjectUploadLinkOutcome s_unauthorizedUpload = new() { Status = OpStatus.Unauthorized };

    private readonly IStaffFileService _service;
    private readonly ConnectionRegistry _registry;

    internal StaffFileHandlers(IStaffFileService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x10C0</c>. Lists the files of a record.</summary>
    [PacketOpcode(IdentityOpCode.ListStaffFiles)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission] on the typed replies: a denial there is answered with MutationResult; StaffFileService enforces
    // the staff record nodes and answers with the typed reply.
    [PermissionCheckedByService(Permissions.StaffRecordRead)]
    public ValueTask HandleListStaffFilesAsync(IPacketContext<ListStaffFiles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListStaffFiles, ListStaffFilesReply, (IStaffFileService Service, Guid RecordId), StaffFileListOutcome>(
            context,
            _registry,
            (_service, context.Packet.RecordId),
            static (rc, state, ct) => state.Service.ListAsync(rc, state.RecordId, ct),
            static (reply, outcome) => StaffFileWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffFileWireMapper.Fill(reply, StaffFileListOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10C2</c>. Gives a link to upload a file.</summary>
    [PacketOpcode(IdentityOpCode.RequestStaffFileUpload)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead, Permissions.StaffRecordManage)]
    public ValueTask HandleRequestStaffFileUploadAsync(IPacketContext<RequestStaffFileUpload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RequestStaffFileUpload p = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestStaffFileUpload, RequestStaffFileUploadReply, (IStaffFileService Service, Guid RecordId, string ContentType, long SizeBytes), RequestObjectUploadLinkOutcome>(
            context,
            _registry,
            (_service, p.RecordId, p.ContentType, p.SizeBytes),
            static (rc, state, ct) => state.Service.RequestUploadAsync(rc, state.RecordId, state.ContentType, state.SizeBytes, ct),
            static (reply, outcome) => StaffFileWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffFileWireMapper.Fill(reply, s_unauthorizedUpload));
    }

    /// <summary>Opcode <c>0x10C4</c>. Makes an uploaded object a file of the record.</summary>
    [PacketOpcode(IdentityOpCode.CompleteStaffFileUpload)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead, Permissions.StaffRecordManage)]
    public ValueTask HandleCompleteStaffFileUploadAsync(IPacketContext<CompleteStaffFileUpload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StaffFileCompletion completion = StaffFileWireMapper.ToCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<CompleteStaffFileUpload, CompleteStaffFileUploadReply, (IStaffFileService Service, StaffFileCompletion Completion), (OpStatus Status, Guid FileId)>(
            context,
            _registry,
            (_service, completion),
            static (rc, state, ct) => state.Service.CompleteUploadAsync(rc, state.Completion, ct),
            static (reply, res) => StaffFileWireMapper.Fill(reply, res.Status, res.FileId),
            static (reply, _) => StaffFileWireMapper.Fill(reply, OpStatus.Unauthorized, Guid.Empty));
    }

    /// <summary>Opcode <c>0x10C6</c>. Records the opening and gives the link.</summary>
    [PacketOpcode(IdentityOpCode.OpenStaffFile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead, Permissions.StaffRecordReveal)]
    public ValueTask HandleOpenStaffFileAsync(IPacketContext<OpenStaffFile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<OpenStaffFile, OpenStaffFileReply, (IStaffFileService Service, Guid FileId), StaffFileLinkOutcome>(
            context,
            _registry,
            (_service, context.Packet.FileId),
            static (rc, state, ct) => state.Service.OpenAsync(rc, state.FileId, ct),
            static (reply, outcome) => StaffFileWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffFileWireMapper.Fill(reply, StaffFileLinkOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10C8</c>. Records the download and gives the link.</summary>
    [PacketOpcode(IdentityOpCode.DownloadStaffFile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.StaffRecordRead, Permissions.StaffRecordReveal)]
    public ValueTask HandleDownloadStaffFileAsync(IPacketContext<DownloadStaffFile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<DownloadStaffFile, DownloadStaffFileReply, (IStaffFileService Service, Guid FileId), StaffFileLinkOutcome>(
            context,
            _registry,
            (_service, context.Packet.FileId),
            static (rc, state, ct) => state.Service.DownloadAsync(rc, state.FileId, ct),
            static (reply, outcome) => StaffFileWireMapper.Fill(reply, outcome),
            static (reply, _) => StaffFileWireMapper.Fill(reply, StaffFileLinkOutcome.Refused(OpStatus.Unauthorized)));
    }

    /// <summary>Opcode <c>0x10CA</c>. Changes name, kind and link.</summary>
    [PacketOpcode(IdentityOpCode.ChangeStaffFile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleChangeStaffFileAsync(IPacketContext<ChangeStaffFile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StaffFileChangeCommand command = StaffFileWireMapper.ToCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, Command: command),
            static (rc, state, ct) => state.Service.ChangeAsync(rc, state.Command, ct));
    }

    /// <summary>Opcode <c>0x10CC</c>. Deletes a file.</summary>
    [PacketOpcode(IdentityOpCode.DeleteStaffFile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.StaffRecordManage)]
    public ValueTask HandleDeleteStaffFileAsync(IPacketContext<DeleteStaffFile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (Service: _service, context.Packet.FileId),
            static (rc, state, ct) => state.Service.DeleteAsync(rc, state.FileId, ct));
    }
}
