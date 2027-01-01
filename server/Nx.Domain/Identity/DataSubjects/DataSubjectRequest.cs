// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.DataSubjects;

/// <summary>
/// One data-subject request row (export or erasure). Holds ids, enums, counters and timestamps only; never a name,
/// e-mail, typed confirmation or error text. The single exception is <see cref="SubjectProviderUserId"/> of the group-sender
/// kinds, which is time-bounded: it is nulled on every terminal status, except that a completed erasure keeps it for
/// <see cref="DataSubjectPolicy.ReplayIdentifierRetention"/> more.
/// </summary>
public sealed record DataSubjectRequest
{
    /// <summary>Gets the owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Gets the request identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the request kind.</summary>
    public required DataSubjectRequestKind Kind { get; init; }

    /// <summary>Gets the subject member (kinds 1 and 2).</summary>
    public MemberId? SubjectMemberId { get; init; }

    /// <summary>Gets the subject customer contact (kinds 3 and 6).</summary>
    public Guid? SubjectContactId { get; init; }

    /// <summary>Gets the channel account of a group sender (kinds 4 and 5).</summary>
    public Guid? SubjectChannelAccountId { get; init; }

    /// <summary>
    /// Gets the raw provider user id of a group sender (kinds 4 and 5). Kept while the request is queued or running, and after
    /// a completed erasure for <see cref="DataSubjectPolicy.ReplayIdentifierRetention"/>; otherwise the store nulls it.
    /// </summary>
    public string? SubjectProviderUserId { get; init; }

    /// <summary>Gets the lifecycle status.</summary>
    public required DataSubjectRequestStatus Status { get; init; }

    /// <summary>Gets the resumable erasure phase (0 = not started).</summary>
    public short Phase { get; init; }

    /// <summary>Gets the administrator who created the request.</summary>
    public required MemberId RequestedBy { get; init; }

    /// <summary>Gets the creation time.</summary>
    public required DateTimeOffset RequestedAt { get; init; }

    /// <summary>Gets the response deadline.</summary>
    public required DateTimeOffset DueAt { get; init; }

    /// <summary>Gets the claim attempt counter.</summary>
    public short Attempts { get; init; }

    /// <summary>Gets the earliest time the worker may claim the request.</summary>
    public required DateTimeOffset NextAttemptAt { get; init; }

    /// <summary>Gets the lease expiry while running.</summary>
    public DateTimeOffset? LockedUntil { get; init; }

    /// <summary>Gets the completion time.</summary>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Gets the export expiry.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Gets the stored export object.</summary>
    public StorageObjectId? ResultObjectId { get; init; }

    /// <summary>Gets the export size in bytes.</summary>
    public long ResultSizeBytes { get; init; }

    /// <summary>Gets the failure code of a failed request (see <see cref="DataSubjectFailureCode"/>).</summary>
    public byte? FailureCode { get; init; }

    /// <summary>Gets the number of exported messages (counter only).</summary>
    public long MessageCount { get; init; }
}

/// <summary>Small enum of request failure reasons (stored instead of error text).</summary>
public enum DataSubjectFailureCode : byte
{
    /// <summary>Unspecified failure.</summary>
    Unknown = 1,

    /// <summary>The export exceeded the configured size cap.</summary>
    TooLarge = 2,

    /// <summary>Object storage rejected or could not store the export.</summary>
    StorageUnavailable = 3,

    /// <summary>The attempt limit was exhausted.</summary>
    AttemptsExhausted = 4,

    /// <summary>The request was cancelled because the subject was erased before the export finished.</summary>
    Cancelled = 5,
}

/// <summary>Existence, erased and last-owner state of a request subject.</summary>
public readonly record struct DataSubjectSubjectState(bool Exists, bool Erased, bool IsLastActiveOwner);

/// <summary>Policy constants and per-deployment settings of the data-subject queue.</summary>
public static class DataSubjectPolicy
{
    /// <summary>Default response deadline in days.</summary>
    public const int DefaultDueDays = 15;

    /// <summary>Default export retention in days.</summary>
    public const int DefaultExportTtlDays = 7;

    /// <summary>Attempts before a request is marked failed.</summary>
    public const int MaxAttempts = 5;

    /// <summary>Worker lease duration.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a completed group-sender erasure keeps the provider user id, so that the erasure journal can repeat it after a
    /// restore. The owner's limit is 48 hours; the hour of margin covers the worker's poll interval.
    /// </summary>
    public static readonly TimeSpan ReplayIdentifierRetention = TimeSpan.FromHours(47);

    /// <summary>Default cap of a generated export in bytes (512 MiB).</summary>
    public const long DefaultExportMaxBytes = 512L * 1024 * 1024;

    /// <summary>Maximum page size of the list operation.</summary>
    public const int MaxListLimit = 100;
}

/// <summary>Per-deployment data-subject settings (deadline, export retention and export size cap, bounded by the Host options).</summary>
public sealed record DataSubjectSettings(
    int DueDays = DataSubjectPolicy.DefaultDueDays,
    int ExportTtlDays = DataSubjectPolicy.DefaultExportTtlDays,
    long ExportMaxBytes = DataSubjectPolicy.DefaultExportMaxBytes);
