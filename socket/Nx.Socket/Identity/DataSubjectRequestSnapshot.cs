// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.DataSubjects;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable data-subject request returned by <c>ListDataSubjectRequests</c> (ids, enums, counters and timestamps only).
/// </summary>
public sealed record DataSubjectRequestSnapshot(
    Guid RequestId,
    DataSubjectRequestKind Kind,
    DataSubjectRequestStatus Status,
    Guid SubjectMemberId,
    long RequestedAtUnixMs,
    long DueAtUnixMs,
    long ExpiresAtUnixMs,
    long ResultSizeBytes,
    bool IsOverdue);

/// <summary>
/// Short-lived export download returned by <c>GetDataSubjectExportDownload</c>. The URL is a bearer credential: never log or store it.
/// </summary>
public sealed record DataSubjectExportDownloadSnapshot(string Url, long ExpiresAtUnixMs, string FileName);
