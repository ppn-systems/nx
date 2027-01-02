// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Storage;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// One worker tick for one organization: expires old exports, claims at most one due request (lease based, so a crashed worker's
/// request is reclaimed) and runs it. Failures back off exponentially and become <c>Failed</c> after
/// <see cref="DataSubjectPolicy.MaxAttempts"/> attempts. Logs carry ids, enums and counters only; never exception messages.
/// </summary>
public sealed class DataSubjectJobRunner
{
    private const string ExportContentType = "application/zip";
    private const int ExpiryBatch = 50;

    private readonly IDataSubjectRequestStore _requests;
    private readonly IDataSubjectStateReader _state;
    private readonly DataSubjectExportBuilder _exportBuilder;
    private readonly DataSubjectErasureRunner _erasureRunner;
    private readonly IStoredObjectWriter _writer;
    private readonly TimeProvider _timeProvider;
    private readonly DataSubjectSettings _settings;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="DataSubjectJobRunner"/>.</summary>
    public DataSubjectJobRunner(
        IDataSubjectRequestStore requests,
        IDataSubjectStateReader state,
        DataSubjectExportBuilder exportBuilder,
        DataSubjectErasureRunner erasureRunner,
        IStoredObjectWriter writer,
        TimeProvider timeProvider,
        DataSubjectSettings settings,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(exportBuilder);
        ArgumentNullException.ThrowIfNull(erasureRunner);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);
        _requests = requests;
        _state = state;
        _exportBuilder = exportBuilder;
        _erasureRunner = erasureRunner;
        _writer = writer;
        _timeProvider = timeProvider;
        _settings = settings;
        _logger = logger;
    }

    /// <summary>Gets the per-process temp directory that holds in-flight export zips.</summary>
    public static string TempDirectory => Path.Combine(Path.GetTempPath(), "nx-dsr");

    /// <summary>Deletes orphaned export zips left by a crashed process; call once at worker start.</summary>
    public static void CleanupOrphanedTempFiles()
    {
        try
        {
            if (Directory.Exists(TempDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(TempDirectory, "*.zip"))
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a file still in use by another process is left for the next start.
        }
    }

    /// <summary>Runs one tick for <paramref name="organizationId"/>; returns the number of requests processed (0 or 1).</summary>
    public async Task<int> RunOnceAsync(OrganizationId organizationId, CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await this.ExpireExportsAsync(organizationId, now, ct).ConfigureAwait(false);
        await _requests.ClearReplayIdentifiersAsync(organizationId, now - DataSubjectPolicy.ReplayIdentifierRetention, ct).ConfigureAwait(false);

        DataSubjectRequest? claimed = await _requests
            .ClaimNextAsync(organizationId, now, now + DataSubjectPolicy.LeaseDuration, ct)
            .ConfigureAwait(false);
        if (claimed is null)
        {
            return 0;
        }

        DataSubjectRequest outcome;
        try
        {
            outcome = claimed.Kind is DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport
                or DataSubjectRequestKind.ContactExport
                ? await this.RunExportAsync(claimed, ct).ConfigureAwait(false)
                : await _erasureRunner.RunAsync(claimed, ct).ConfigureAwait(false);
        }
        catch (DataSubjectExportTooLargeException)
        {
            outcome = await this.FailAsync(claimed, DataSubjectFailureCode.TooLarge, permanent: true, nameof(DataSubjectExportTooLargeException), ct).ConfigureAwait(false);
        }
        catch (DataSubjectTransientException ex)
        {
            outcome = await this.FailAsync(claimed, ex.Code, permanent: false, nameof(DataSubjectTransientException), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            outcome = await this.FailAsync(claimed, DataSubjectFailureCode.Unknown, permanent: false, ex.GetType().Name, ct).ConfigureAwait(false);
        }

        _logger.DataSubjectRequestFinished(organizationId.Value, outcome.Id, (byte)outcome.Kind, (byte)outcome.Status, outcome.Phase);
        return 1;
    }

    private async Task<DataSubjectRequest> RunExportAsync(DataSubjectRequest request, CancellationToken ct)
    {
        OrganizationId organization = request.OrganizationId;
        bool groupSender = request.Kind == DataSubjectRequestKind.GroupSenderExport;
        bool contact = request.Kind == DataSubjectRequestKind.ContactExport;
        Guid contactId = Guid.Empty;
        MemberId subject = default;
        if (contact)
        {
            contactId = request.SubjectContactId ?? throw new InvalidOperationException("A contact export needs a subject contact.");
        }
        else if (groupSender)
        {
            if (request.SubjectChannelAccountId is null || string.IsNullOrEmpty(request.SubjectProviderUserId))
            {
                throw new InvalidOperationException("A group-sender export needs a channel account and a provider user id.");
            }
        }
        else
        {
            subject = request.SubjectMemberId ?? throw new InvalidOperationException("An export needs a subject member.");
        }

        StorageObjectId objectId = request.ResultObjectId ?? new StorageObjectId(request.Id);
        string fileName = groupSender
            ? string.Create(CultureInfo.InvariantCulture, $"group-sender-export-{request.Id:N}.zip")
            : contact
                ? string.Create(CultureInfo.InvariantCulture, $"customer-export-{request.Id:N}.zip")
                : string.Create(CultureInfo.InvariantCulture, $"member-export-{request.Id:N}.zip");

        // An erased subject never gets a new export (the erasure also cancels exports already queued).
        bool erased = contact
            ? await this.IsContactErasedAsync(organization, contactId, ct).ConfigureAwait(false)
            : !groupSender && await _state.IsMemberErasedAsync(organization, subject, ct).ConfigureAwait(false);
        if (erased)
        {
            DataSubjectRequest cancelled = request with
            {
                Status = DataSubjectRequestStatus.Failed,
                LockedUntil = null,
                FailureCode = (byte)DataSubjectFailureCode.Cancelled,
            };
            _ = await _requests.SaveAsync(cancelled, null, ct).ConfigureAwait(false);
            return cancelled;
        }

        _ = Directory.CreateDirectory(TempDirectory);
        string path = Path.Combine(TempDirectory, string.Create(CultureInfo.InvariantCulture, $"{request.Id:N}.zip"));
        FileStreamOptions options = new()
        {
            Mode = FileMode.Create,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        FileStream file = new(path, options);
        await using (file.ConfigureAwait(false))
        {
            DataSubjectExportResult built = await _exportBuilder.BuildAsync(request, file, _settings.ExportMaxBytes, ct).ConfigureAwait(false);
            await file.FlushAsync(ct).ConfigureAwait(false);
            file.Position = 0;

            DateTimeOffset now = _timeProvider.GetUtcNow();
            string key = StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.DataExport, objectId);
            await _requests.EnsureExportObjectAsync(
                new StorageObjectRecord
                {
                    OrganizationId = organization,
                    Id = objectId,
                    UploaderId = request.RequestedBy,
                    RoomId = null,
                    Purpose = StorageObjectPurpose.DataExport,
                    ObjectKey = key,
                    OriginalFileName = fileName,
                    ContentType = ExportContentType,
                    SizeBytes = built.SizeBytes,
                    Status = StorageObjectStatus.Pending,
                    CreatedAt = now,
                },
                ct).ConfigureAwait(false);

            bool stored = await _writer.PutAsync(organization, objectId, key, ExportContentType, file, built.SizeBytes, ct).ConfigureAwait(false);
            if (!stored)
            {
                throw new DataSubjectTransientException(DataSubjectFailureCode.StorageUnavailable);
            }

            now = _timeProvider.GetUtcNow();
            DataSubjectRequest completed = request with
            {
                Status = DataSubjectRequestStatus.Completed,
                Phase = 4,
                CompletedAt = now,
                ExpiresAt = now.AddDays(_settings.ExportTtlDays),
                LockedUntil = null,
                ResultObjectId = objectId,
                ResultSizeBytes = built.SizeBytes,
                MessageCount = built.MessageCount,
                FailureCode = null,
            };
            AuditLogEntry audit = AuditLogEntry.Create(
                organization,
                request.RequestedBy,
                AuditAction.DataSubjectExportGenerated,
                now,
                targetMemberId: groupSender || contact ? null : subject,
                detailJson: DataSubjectAuditDetail.DataSubjectRequestId(request.Id),
                targetKind: AuditTargetKind.DataSubjectRequest,
                targetId: request.Id);
            bool changed = await _requests.CompleteExportAsync(completed, audit, now, ct).ConfigureAwait(false);
            if (!changed)
            {
                // Refused by the compare-and-set (for example the subject was erased while the zip was being built): the zip
                // must not stay reachable, so it is queued for deletion and the stored state is reported.
                DataSubjectRequest? current = await _requests.GetAsync(organization, request.Id, ct).ConfigureAwait(false);
                if (current is null || current.Status != DataSubjectRequestStatus.Completed)
                {
                    _ = await _requests.QueueObjectDeletionAsync(organization, objectId, now, ct).ConfigureAwait(false);
                    return current ?? completed with { Status = DataSubjectRequestStatus.Failed, FailureCode = (byte)DataSubjectFailureCode.Cancelled };
                }
            }

            return completed;
        }
    }

    // Merged since the request was made: the contact that holds the data now is the one that may have been erased.
    private async Task<bool> IsContactErasedAsync(OrganizationId organization, Guid contactId, CancellationToken ct)
    {
        Guid root = await _state.GetContactMergeRootAsync(organization, contactId, ct).ConfigureAwait(false);
        return (await _state.GetContactStateAsync(organization, root, ct).ConfigureAwait(false)).Erased;
    }

    private async Task<DataSubjectRequest> FailAsync(DataSubjectRequest claimed, DataSubjectFailureCode code, bool permanent, string exceptionType, CancellationToken ct)
    {
        _logger.DataSubjectRequestAttemptFailed(
            claimed.OrganizationId.Value,
            claimed.Id,
            (byte)claimed.Kind,
            claimed.Phase,
            claimed.Attempts,
            (byte)code,
            exceptionType);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool exhausted = permanent || claimed.Attempts >= DataSubjectPolicy.MaxAttempts;
        DataSubjectRequest next;
        if (exhausted)
        {
            next = claimed with
            {
                Status = DataSubjectRequestStatus.Failed,
                LockedUntil = null,
                FailureCode = (byte)(permanent ? code : DataSubjectFailureCode.AttemptsExhausted),
            };
        }
        else
        {
            double minutes = Math.Min(Math.Pow(2, claimed.Attempts), 60);
            next = claimed with
            {
                Status = DataSubjectRequestStatus.Queued,
                LockedUntil = null,
                NextAttemptAt = now.AddMinutes(minutes),
            };
        }

        _ = await _requests.SaveAsync(next, null, ct).ConfigureAwait(false);
        return next;
    }

    private async Task ExpireExportsAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<DataSubjectRequest> expired = await _requests.ListExpiredExportsAsync(organizationId, now, ExpiryBatch, ct).ConfigureAwait(false);
        for (int i = 0; i < expired.Count; i++)
        {
            DataSubjectRequest request = expired[i];
            try
            {
                if (request.ResultObjectId is { } objectId)
                {
                    _ = await _requests.QueueObjectDeletionAsync(organizationId, objectId, now, ct).ConfigureAwait(false);
                }

                _ = await _requests.SaveAsync(request with { Status = DataSubjectRequestStatus.Expired, LockedUntil = null }, null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // The row stays Completed and is retried on the next tick.
                _logger.DataSubjectExpiryDeferred(organizationId.Value, request.Id, ex.GetType().Name);
            }
        }
    }
}

/// <summary>A failure that a later attempt may not meet again.</summary>
internal sealed class DataSubjectTransientException : Exception
{
    public DataSubjectTransientException(DataSubjectFailureCode code)
        : base("A transient data-subject failure occurred.")
        => this.Code = code;

    public DataSubjectFailureCode Code { get; }
}
