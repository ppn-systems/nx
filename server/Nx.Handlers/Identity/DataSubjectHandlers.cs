// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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

    /// <summary>Opcode <c>0x104A</c>. Creates a member export, member erasure or contact erasure request.</summary>
    [PacketOpcode(IdentityOpCode.CreateDataSubjectRequest)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: the service returns Forbidden so the typed reply carries Status.
    public async ValueTask HandleCreateDataSubjectRequestAsync(IPacketContext<CreateDataSubjectRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        // The typed confirmation is never kept: capture it and drop the packet's reference immediately.
        string confirmation = context.Packet.Confirmation;
        context.Packet.Confirmation = string.Empty;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendCreateReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, Guid requestId) = await _service
            .CreateAsync(rc, context.Packet.Kind, context.Packet.TargetMemberId, context.Packet.TargetContactId, confirmation, ct)
            .ConfigureAwait(false);
        await SendCreateReplyAsync(sender, status, requestId, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x104C</c>. Lists data-subject requests, newest first.</summary>
    [PacketOpcode(IdentityOpCode.ListDataSubjectRequests)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleListDataSubjectRequestsAsync(IPacketContext<ListDataSubjectRequests> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendListReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<DataSubjectRequestView> items) = await _service
            .ListAsync(rc, context.Packet.Limit, context.Packet.BeforeRequestId, ct)
            .ConfigureAwait(false);
        await SendListReplyAsync(sender, status, ToWire(items), ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x104E</c>. Returns a short-lived download URL of a completed export.</summary>
    [PacketOpcode(IdentityOpCode.GetDataSubjectExportDownload)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleGetDataSubjectExportDownloadAsync(IPacketContext<GetDataSubjectExportDownload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendDownloadReplyAsync(sender, OpStatus.Unauthorized, string.Empty, 0, string.Empty, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, string url, DateTimeOffset expiresAt, string fileName) = await _service
            .GetExportDownloadAsync(rc, context.Packet.RequestId, ct)
            .ConfigureAwait(false);
        await SendDownloadReplyAsync(
            sender,
            status,
            url,
            status == OpStatus.Ok ? expiresAt.ToUnixTimeMilliseconds() : 0,
            fileName,
            ct).ConfigureAwait(false);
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
                SubjectContactId = r.SubjectContactId ?? Guid.Empty,
                RequestedBy = r.RequestedBy.Value,
                RequestedAtUnixMs = r.RequestedAt.ToUnixTimeMilliseconds(),
                DueAtUnixMs = r.DueAt.ToUnixTimeMilliseconds(),
                CompletedAtUnixMs = r.CompletedAt?.ToUnixTimeMilliseconds() ?? 0,
                ExpiresAtUnixMs = r.ExpiresAt?.ToUnixTimeMilliseconds() ?? 0,
                ResultSizeBytes = r.ResultSizeBytes,
                FailureCode = r.FailureCode ?? 0,
                IsOverdue = items[i].IsOverdue,
            };
        }

        return result;
    }

    private static ValueTask SendCreateReplyAsync(IPacketSender sender, OpStatus status, Guid requestId, CancellationToken ct)
        => PacketReplies.ReplyAsync<CreateDataSubjectRequestReply, (OpStatus Status, Guid RequestId)>(
            sender,
            (status, requestId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.RequestId = state.RequestId;
            },
            ct);

    private static ValueTask SendListReplyAsync(IPacketSender sender, OpStatus status, DataSubjectRequestWire[] items, CancellationToken ct)
        => PacketReplies.ReplyAsync<ListDataSubjectRequestsReply, (OpStatus Status, DataSubjectRequestWire[] Items)>(
            sender,
            (status, items),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Items = state.Items;
            },
            ct);

    private static ValueTask SendDownloadReplyAsync(
        IPacketSender sender,
        OpStatus status,
        string url,
        long expiresAtUnixMs,
        string fileName,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<GetDataSubjectExportDownloadReply, (OpStatus Status, string Url, long ExpiresAtUnixMs, string FileName)>(
            sender,
            (status, url, expiresAtUnixMs, fileName),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Url = state.Url;
                reply.ExpiresAtUnixMs = state.ExpiresAtUnixMs;
                reply.FileName = state.FileName;
            },
            ct);
}
