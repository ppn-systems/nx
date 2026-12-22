// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

/// <summary>Organization-admin operations over PDP data-subject requests.</summary>
public interface IDataSubjectService
{
    /// <summary>Creates (or returns the existing active) request.</summary>
    Task<(OpStatus Status, Guid RequestId)> CreateAsync(
        RequestContext context,
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>Creates (or returns the existing active) export or anonymisation request of a Zalo group sender (kinds 4 and 5).</summary>
    Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderAsync(
        RequestContext context,
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>Lists requests, newest first.</summary>
    Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestView> Items)> ListAsync(
        RequestContext context,
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default);

    /// <summary>Returns a short-lived download URL of a completed, unexpired export.</summary>
    Task<(OpStatus Status, string Url, DateTimeOffset ExpiresAt, string FileName)> GetExportDownloadAsync(
        RequestContext context,
        Guid requestId,
        CancellationToken ct = default);
}

/// <summary>A request plus its server-computed overdue flag.</summary>
public sealed record DataSubjectRequestView(DataSubjectRequest Request, bool IsOverdue);
