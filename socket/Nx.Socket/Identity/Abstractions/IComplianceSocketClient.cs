// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Identity.Compliance;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Audit log, privacy notice and data-subject requests.</summary>
public interface IComplianceSocketClient
{
    /// <summary>Reads the caller's own privacy-notice acknowledgement status; <see langword="null"/> on a non-<c>Ok</c> status.</summary>
    Task<PrivacyNoticeStatusSnapshot?> GetPrivacyNoticeStatusAsync(CancellationToken ct = default);

    /// <summary>Records that the caller read and accepted privacy-notice <paramref name="version"/>.</summary>
    Task<OpStatus> AcknowledgePrivacyNoticeAsync(int version, CancellationToken ct = default);

    /// <summary>Reads one page of the organization audit log, newest first.</summary>
    Task<(OpStatus Status, IReadOnlyList<AuditEntrySnapshot> Entries, bool HasMore)> ListAuditLogAsync(
        AuditLogFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Reads one page of the organization audit log, newest first, with how many entries match: of one of
    /// <see cref="AuditLogFilter.Actions"/>, older than <see cref="AuditLogFilter.BeforeId"/> or directly newer than
    /// <see cref="AuditLogFilter.AfterId"/>.
    /// </summary>
    Task<AuditLogPage> ReadAuditLogAsync(AuditLogFilter filter, CancellationToken ct = default);

    /// <summary>
    /// Creates a data-subject request: export (<paramref name="kind"/> 1) or member erasure (2) for <paramref name="targetMemberId"/>,
    /// or customer-contact erasure (3) for <paramref name="targetContactId"/>. <paramref name="confirmation"/> is the typed
    /// confirmation for erasure kinds and is never stored by the client.
    /// </summary>
    Task<(OpStatus Status, Guid RequestId)> CreateDataSubjectRequestAsync(
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>
    /// Creates an export (<paramref name="kind"/> 4) or anonymisation (5) request for one Zalo group sender of
    /// <paramref name="channelAccountId"/>. <paramref name="providerUserId"/> and <paramref name="confirmation"/> are never stored
    /// by the client.
    /// </summary>
    Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderRequestAsync(
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>Lists data-subject requests, newest first; pass the last request id as <paramref name="beforeRequestId"/> for the next page.</summary>
    Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestSnapshot> Items)> ListDataSubjectRequestsAsync(
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default);

    /// <summary>Requests a short-lived download URL of a completed export; <see langword="null"/> on a non-<c>Ok</c> status.</summary>
    Task<(OpStatus Status, DataSubjectExportDownloadSnapshot? Download)> GetDataSubjectExportDownloadAsync(
        Guid requestId,
        CancellationToken ct = default);
}
