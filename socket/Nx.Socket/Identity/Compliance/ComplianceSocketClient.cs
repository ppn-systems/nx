// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.DataSubjects.S2C;
using Nx.Contracts.Identity.Privacy.C2S;
using Nx.Contracts.Identity.Privacy.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Compliance;

/// <summary>Audit log, privacy notice and data-subject requests.</summary>
internal sealed class ComplianceSocketClient : IComplianceSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ComplianceSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<PrivacyNoticeStatusSnapshot?> GetPrivacyNoticeStatusAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetPrivacyNoticeStatus> lease = PacketFactory<GetPrivacyNoticeStatus>.Acquire();
        using GetPrivacyNoticeStatusReply reply = await _channel
            .RequestAsync<GetPrivacyNoticeStatusReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Status != OpStatus.Ok)
        {
            return null;
        }

        return new PrivacyNoticeStatusSnapshot(
            reply.CurrentVersion,
            reply.AcknowledgedVersion);
    }

    /// <inheritdoc />
    public Task<OpStatus> AcknowledgePrivacyNoticeAsync(int version, CancellationToken ct = default)
        => _channel.SendMutationAsync<AcknowledgePrivacyNotice>(
            p => p.Version = version,
            ct);

    /// <summary>Reads one page of the organization audit log, newest first.</summary>
    public Task<(OpStatus Status, IReadOnlyList<AuditEntrySnapshot> Entries, bool HasMore)> ListAuditLogAsync(
        AuditLogFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return _channel.RequestPooledAsync<ListAuditLog, ListAuditLogReply, (OpStatus, IReadOnlyList<AuditEntrySnapshot>, bool)>(
            packet => PopulateListAuditLog(packet, filter),
            static reply => (reply.Status, CopyAuditEntries(reply.Entries), reply.HasMore),
            ct);
    }

    /// <summary>Reads one page of the organization audit log with its total.</summary>
    public Task<AuditLogPage> ReadAuditLogAsync(AuditLogFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return _channel.RequestPooledAsync<ListAuditLog, ListAuditLogReply, AuditLogPage>(
            packet => PopulateListAuditLog(packet, filter),
            static reply => new AuditLogPage(reply.Status, CopyAuditEntries(reply.Entries), reply.HasMore, new PagedTotal(reply.Total, reply.TotalIsMore)),
            ct);
    }

    /// <summary>Creates a data-subject request.</summary>
    public Task<(OpStatus Status, Guid RequestId)> CreateDataSubjectRequestAsync(
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (OpStatus, Guid)>(
            packet => PopulateCreateDataSubjectRequest(packet, kind, targetMemberId, targetContactId, confirmation),
            static reply => (reply.Status, reply.RequestId),
            ct);

    /// <summary>Creates an export or anonymisation request for one Zalo group sender.</summary>
    public Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderRequestAsync(
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (OpStatus, Guid)>(
            packet => PopulateCreateGroupSenderRequest(packet, kind, channelAccountId, providerUserId, confirmation),
            static reply => (reply.Status, reply.RequestId),
            ct);

    /// <summary>Lists data-subject requests, newest first.</summary>
    public Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestSnapshot> Items)> ListDataSubjectRequestsAsync(
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListDataSubjectRequests, ListDataSubjectRequestsReply, (OpStatus, IReadOnlyList<DataSubjectRequestSnapshot>)>(
            packet =>
            {
                packet.Limit = limit;
                packet.BeforeRequestId = beforeRequestId;
            },
            static reply => (reply.Status, CopyDataSubjectRequests(reply.Items)),
            ct);

    /// <summary>Requests a short-lived export download URL.</summary>
    public Task<(OpStatus Status, DataSubjectExportDownloadSnapshot? Download)> GetDataSubjectExportDownloadAsync(
        Guid requestId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetDataSubjectExportDownload, GetDataSubjectExportDownloadReply, (OpStatus, DataSubjectExportDownloadSnapshot?)>(
            packet => packet.RequestId = requestId,
            static reply => (
                reply.Status,
                reply.Status == OpStatus.Ok
                    ? new DataSubjectExportDownloadSnapshot(reply.Url ?? string.Empty)
                    : null),
            ct);

    internal static void PopulateCreateGroupSenderRequest(
        CreateDataSubjectRequest packet,
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string? providerUserId,
        string? confirmation)
    {
        packet.Kind = kind;
        packet.TargetMemberId = Guid.Empty;
        packet.TargetContactId = Guid.Empty;
        packet.TargetChannelAccountId = channelAccountId;
        packet.TargetProviderUserId = providerUserId?.Trim() ?? string.Empty;
        packet.Confirmation = confirmation ?? string.Empty;
    }

    internal static void PopulateCreateDataSubjectRequest(
        CreateDataSubjectRequest packet,
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string? confirmation)
    {
        packet.Kind = kind;
        packet.TargetMemberId = targetMemberId;
        packet.TargetContactId = targetContactId;
        packet.Confirmation = confirmation ?? string.Empty;
    }

    internal static DataSubjectRequestSnapshot[] CopyDataSubjectRequests(DataSubjectRequestWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        DataSubjectRequestSnapshot[] result = new DataSubjectRequestSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            DataSubjectRequestWire w = wires[i];
            result[i] = new DataSubjectRequestSnapshot(
                w.RequestId,
                w.Kind,
                w.Status,
                w.SubjectMemberId,
                w.RequestedAtUnixMs,
                w.DueAtUnixMs,
                w.ExpiresAtUnixMs,
                w.ResultSizeBytes,
                w.IsOverdue);
        }

        return result;
    }

    internal static void PopulateListAuditLog(ListAuditLog packet, AuditLogFilter filter)
    {
        packet.ActorMemberId = filter.ActorMemberId;
        packet.Actions = filter.Actions.Count > 0 ? [.. filter.Actions] : filter.Action == AuditAction.None ? [] : [filter.Action];
        packet.TargetMemberId = filter.TargetMemberId;
        packet.FromUnixMs = filter.FromUnixMs;
        packet.ToUnixMs = filter.ToUnixMs;
        packet.BeforeId = filter.BeforeId;
        packet.AfterId = filter.AfterId;
        packet.Limit = filter.Limit;
    }

    internal static AuditEntrySnapshot[] CopyAuditEntries(AuditEntryWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        AuditEntrySnapshot[] result = new AuditEntrySnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            AuditEntryWire wire = wires[i];
            result[i] = new AuditEntrySnapshot(
                wire.Id,
                wire.CreatedAtUnixMs,
                wire.Action,
                wire.ActorMemberId,
                wire.ActorDisplayName ?? string.Empty,
                wire.TargetKind,
                wire.TargetId,
                wire.TargetMemberId,
                wire.TargetDisplayName ?? string.Empty,
                wire.Detail ?? string.Empty);
        }

        return result;
    }
}
