// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.DataSubjects.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles PDP data-subject request packets (<c>0x104A–0x104F</c>): create, list and export download. The service
/// enforces <c>compliance.export</c> / <c>compliance.erase</c> and answers typed <c>Status</c> replies.
/// </summary>
[PacketHandler("Nx.Identity.DataSubject")]
public sealed class DataSubjectHandlers
{
    private readonly IDataSubjectService _service;
    private readonly ConnectionRegistry _registry;

    internal DataSubjectHandlers(IDataSubjectService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x104A</c>. Creates a member export, member erasure, contact erasure or Zalo group-sender export or anonymisation request.</summary>
    [PacketOpcode(IdentityOpCode.CreateDataSubjectRequest)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: the service returns Forbidden so the typed reply carries Status.
    public ValueTask HandleCreateDataSubjectRequestAsync(IPacketContext<CreateDataSubjectRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The typed confirmation is never kept: capture it and drop the packet's reference immediately.
        string confirmation = context.Packet.Confirmation;
        context.Packet.Confirmation = string.Empty;
        // The group sender's provider id is personal data: capture it and drop the packet's reference too.
        string providerUserId = context.Packet.TargetProviderUserId;
        context.Packet.TargetProviderUserId = string.Empty;
        Guid targetChannelAccountId = context.Packet.TargetChannelAccountId;

        DataSubjectRequestKind kind = context.Packet.Kind;
        Guid targetMemberId = context.Packet.TargetMemberId;
        Guid targetContactId = context.Packet.TargetContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (IDataSubjectService Service, DataSubjectRequestKind Kind, Guid TargetMemberId, Guid TargetContactId, string Confirmation, Guid TargetChannelAccountId, string ProviderUserId), (OpStatus Status, Guid RequestId)>(
            context,
            this._registry,
            (this._service, kind, targetMemberId, targetContactId, confirmation, targetChannelAccountId, providerUserId),
            static (rc, state, ct) => state.Kind is DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.GroupSenderErasure
                ? state.Service.CreateGroupSenderAsync(rc, state.Kind, state.TargetChannelAccountId, state.ProviderUserId, state.Confirmation, ct)
                : state.Service.CreateAsync(rc, state.Kind, state.TargetMemberId, state.TargetContactId, state.Confirmation, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RequestId = res.RequestId;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RequestId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x104C</c>. Lists data-subject requests, newest first.</summary>
    [PacketOpcode(IdentityOpCode.ListDataSubjectRequests)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleListDataSubjectRequestsAsync(IPacketContext<ListDataSubjectRequests> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        int limit = context.Packet.Limit;
        Guid before = context.Packet.BeforeRequestId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListDataSubjectRequests, ListDataSubjectRequestsReply, (IDataSubjectService Service, int Limit, Guid Before), (OpStatus Status, DataSubjectRequestWire[] Items)>(
            context,
            this._registry,
            (this._service, limit, before),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<DataSubjectRequestView> items) = await state.Service
                    .ListAsync(rc, state.Limit, state.Before, ct)
                    .ConfigureAwait(false);
                return (status, ToWire(items));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Items = res.Items;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Items = [];
            });
    }

    /// <summary>Opcode <c>0x104E</c>. Returns a short-lived download URL of a completed export.</summary>
    [PacketOpcode(IdentityOpCode.GetDataSubjectExportDownload)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleGetDataSubjectExportDownloadAsync(IPacketContext<GetDataSubjectExportDownload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid requestId = context.Packet.RequestId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetDataSubjectExportDownload, GetDataSubjectExportDownloadReply, (IDataSubjectService Service, Guid RequestId), (OpStatus Status, string Url, long ExpiresAtUnixMs, string FileName)>(
            context,
            this._registry,
            (this._service, requestId),
            static async (rc, state, ct) =>
            {
                (OpStatus status, string url, DateTimeOffset expiresAt, string fileName) = await state.Service
                    .GetExportDownloadAsync(rc, state.RequestId, ct)
                    .ConfigureAwait(false);
                return (status, url, status == OpStatus.Ok ? expiresAt.ToUnixTimeMilliseconds() : 0, fileName);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Url = res.Url;
                reply.ExpiresAtUnixMs = res.ExpiresAtUnixMs;
                reply.FileName = res.FileName;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Url = string.Empty;
                reply.ExpiresAtUnixMs = 0;
                reply.FileName = string.Empty;
            });
    }

    private static DataSubjectRequestWire[] ToWire(IReadOnlyList<DataSubjectRequestView> items)
    {
        DataSubjectRequestWire[] result = new DataSubjectRequestWire[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            DataSubjectRequest r = items[i].Request;
            result[i] = new DataSubjectRequestWire
            {
                RequestId = r.Id,
                Kind = r.Kind,
                Status = r.Status,
                SubjectMemberId = r.SubjectMemberId?.Value ?? Guid.Empty,
                RequestedAtUnixMs = r.RequestedAt.ToUnixTimeMilliseconds(),
                DueAtUnixMs = r.DueAt.ToUnixTimeMilliseconds(),
                ExpiresAtUnixMs = r.ExpiresAt?.ToUnixTimeMilliseconds() ?? 0,
                ResultSizeBytes = r.ResultSizeBytes,
                IsOverdue = items[i].IsOverdue,
            };
        }

        return result;
    }

}
