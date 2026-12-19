// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Identity;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable data-subject request returned by <c>ListDataSubjectRequests</c> (ids, enums, counters and timestamps only).
/// </summary>
public sealed record DataSubjectRequestSnapshot(
    Guid RequestId,
    DataSubjectRequestKind Kind,
    DataSubjectRequestStatus Status,
    Guid SubjectMemberId,
    Guid SubjectContactId,
    Guid RequestedBy,
    long RequestedAtUnixMs,
    long DueAtUnixMs,
    long CompletedAtUnixMs,
    long ExpiresAtUnixMs,
    long ResultSizeBytes,
    byte FailureCode,
    bool IsOverdue);

/// <summary>
/// Short-lived export download returned by <c>GetDataSubjectExportDownload</c>. The URL is a bearer credential: never log or store it.
/// </summary>
public sealed record DataSubjectExportDownloadSnapshot(string Url, long ExpiresAtUnixMs, string FileName);
