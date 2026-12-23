// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;

namespace Nx.Application.Retention;

/// <summary>Counts of one organization purge pass (no identifiers, no content).</summary>
/// <param name="MessagesTombstoned">Messages whose body and attachment columns were cleared.</param>
/// <param name="ObjectsQueued">Attachment, unsent chat file, unheld customer media and unused profile picture objects queued for physical deletion.</param>
/// <param name="ObjectsDeleted">Queued objects confirmed deleted (row removed).</param>
/// <param name="ObjectsDeferred">Queued objects whose deletion failed or could not be attempted.</param>
/// <param name="AuditRowsDeleted">Audit rows removed.</param>
/// <param name="DeviceSessionsDeleted">Device session rows removed.</param>
/// <param name="NotificationsDeleted">Push outbox rows removed.</param>
/// <param name="CareFiguresDeleted">Customer-care wait and counter rows removed.</param>
/// <param name="AnnouncementsDeleted">Ended announcements removed.</param>
public readonly record struct RetentionPassResult(
    int MessagesTombstoned,
    int ObjectsQueued,
    int ObjectsDeleted,
    int ObjectsDeferred,
    int AuditRowsDeleted,
    int DeviceSessionsDeleted,
    int NotificationsDeleted,
    int CareFiguresDeleted,
    int AnnouncementsDeleted);

/// <summary>
/// Applies the retention policy: tombstones expired and cleared messages, queues unsent chat files, unheld customer media and unused profile pictures, deletes stored objects through a durable retry queue
/// (the row is removed only after the object is confirmed gone), and ages out sign-in, audit and push outbox records. Organizations under legal hold
/// are skipped. Logs carry only the organization id and counts.
/// </summary>
public sealed class RetentionPurgeService
{
    /// <summary>Messages, audit rows and sessions handled per batch is configurable; this is the default message batch.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>Default cap on batches per phase and organization per pass.</summary>
    public const int DefaultMaxBatchesPerCall = 20;

    /// <summary>Audit rows and device sessions deleted per batch.</summary>
    public const int RecordBatchSize = 1000;

    /// <summary>Queued objects deleted per organization per pass.</summary>
    public const int ObjectsPerPass = 100;

    /// <summary>Cleared-history rooms handled per organization per pass.</summary>
    public const int RoomsPerPass = 20;

    /// <summary>
    /// How long after a recall the attachment object is promoted to the delete queue. Recall has no undo, so the grace only covers the last
    /// presigned download URL a client may still hold (<c>StorageDomainPolicy.TicketLifetime</c>, 5 minutes).
    /// </summary>
    public static readonly TimeSpan RecalledAttachmentGrace = TimeSpan.FromHours(1);

    /// <summary>The time between an upload and its use: a younger profile picture that nothing holds yet is kept.</summary>
    public static readonly TimeSpan UnusedProfilePictureGrace = TimeSpan.FromHours(24);

    /// <summary>The time between the upload of a chat file and the send of its message: a younger file that nothing holds is kept.</summary>
    public static readonly TimeSpan UnsentChatAttachmentGrace = TimeSpan.FromHours(24);

    /// <summary>The oldest chat file the sweep looks at, so that a pass costs what was uploaded lately and not every file ever kept.</summary>
    public static readonly TimeSpan UnsentChatAttachmentWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// The time a connector's copy of customer media has to reach its message or contact: a younger copy that nothing holds is kept.
    /// </summary>
    public static readonly TimeSpan UnheldCustomerMediaGrace = TimeSpan.FromHours(24);

    /// <summary>The oldest customer media the sweep looks at, so that a pass costs what was copied lately and not every copy ever kept.</summary>
    public static readonly TimeSpan UnheldCustomerMediaWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// How long a push outbox row is kept after it was due. The push worker fails pending rows long before this, so an older row can never
    /// produce a notification.
    /// </summary>
    internal static readonly TimeSpan NotificationOutboxRetention = TimeSpan.FromDays(7);

    /// <summary>How long the customer-care figures (figures about members at work) are kept.</summary>
    public static readonly TimeSpan CareFiguresRetention = TimeSpan.FromDays(400);

    private readonly IRetentionStore _retention;
    private readonly IStorageObjectStore _objects;
    private readonly IStoredObjectInspector? _inspector;
    private readonly IRetentionPolicyProvider _policies;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly int _batchSize;
    private readonly int _maxBatches;

    /// <summary>Initializes a new <see cref="RetentionPurgeService"/>; a <see langword="null"/> <paramref name="inspector"/> defers object deletion.</summary>
    public RetentionPurgeService(
        IRetentionStore retention,
        IStorageObjectStore objects,
        IStoredObjectInspector? inspector,
        IRetentionPolicyProvider policies,
        TimeProvider time,
        ILogger logger,
        int batchSize = DefaultBatchSize,
        int maxBatchesPerCall = DefaultMaxBatchesPerCall)
    {
        ArgumentNullException.ThrowIfNull(retention);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatchesPerCall);

        _retention = retention;
        _objects = objects;
        _inspector = inspector;
        _policies = policies;
        _time = time;
        _logger = logger;
        _batchSize = batchSize;
        _maxBatches = maxBatchesPerCall;
    }

    /// <summary>Runs one pass over every organization not under legal hold; one failing organization never stops the others.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One organization failing must not block the others.")]
    public async Task PurgeAllAsync(CancellationToken ct)
    {
        IReadOnlyList<OrganizationRetentionState> organizations = await _retention.ListOrganizationRetentionStateAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < organizations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            OrganizationRetentionState state = organizations[i];
            if (state.LegalHold)
            {
                continue;
            }

            try
            {
                _ = await this.PurgeOrganizationAsync(state.OrganizationId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.RetentionOrganizationFailed(state.OrganizationId.Value, ex.GetType().Name);
            }
        }
    }

    /// <summary>Runs one pass for <paramref name="organizationId"/> (the caller has already excluded legal-hold organizations; every statement also enforces the hold).</summary>
    public async Task<RetentionPassResult> PurgeOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
    {
        RetentionPolicy policy = await _policies.GetAsync(organizationId, ct).ConfigureAwait(false);
        DateTimeOffset now = _time.GetUtcNow();

        int tombstoned = 0;
        int queued = 0;

        // 1. Disappearing messages past their grace.
        DateTimeOffset expiredBefore = now - policy.ExpiredMessageGrace;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            TombstoneBatchResult result = await _retention
                .TombstoneExpiredMessagesAsync(organizationId, expiredBefore, now, _batchSize, ct)
                .ConfigureAwait(false);
            tombstoned += result.MessagesTombstoned;
            queued += result.ObjectsQueued;
            if (result.MessagesTombstoned < _batchSize)
            {
                break;
            }
        }

        // 2. History every member has cleared (opt-in policy).
        if (policy.PurgeClearedHistory)
        {
            (int clearedMessages, int clearedObjects) = await this.PurgeClearedHistoryAsync(organizationId, now, ct).ConfigureAwait(false);
            tombstoned += clearedMessages;
            queued += clearedObjects;
        }

        // 3. Sign-in records and audit rows.
        int sessionsDeleted = 0;
        DateTimeOffset signInCutoff = now - policy.SignInRecordRetention;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int deleted = await _retention.PurgeDeviceSessionsAsync(organizationId, signInCutoff, RecordBatchSize, ct).ConfigureAwait(false);
            sessionsDeleted += deleted;
            if (deleted < RecordBatchSize)
            {
                break;
            }
        }

        int auditDeleted = 0;
        DateTimeOffset auditCutoff = now - policy.AuditRetention;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int deleted = await _retention.PurgeAuditLogAsync(organizationId, signInCutoff, auditCutoff, RecordBatchSize, ct).ConfigureAwait(false);
            auditDeleted += deleted;
            if (deleted < RecordBatchSize)
            {
                break;
            }
        }

        // Ended announcements and their receipts are kept as long as the audit rows about them.
        int announcementsDeleted = 0;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int deleted = await _retention.PurgeAnnouncementsAsync(organizationId, auditCutoff, RecordBatchSize, ct).ConfigureAwait(false);
            announcementsDeleted += deleted;
            if (deleted < RecordBatchSize)
            {
                break;
            }
        }

        int notificationsDeleted = 0;
        DateTimeOffset notificationCutoff = now - NotificationOutboxRetention;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int deleted = await _retention.PurgeNotificationOutboxAsync(organizationId, notificationCutoff, RecordBatchSize, ct).ConfigureAwait(false);
            notificationsDeleted += deleted;
            if (deleted < RecordBatchSize)
            {
                break;
            }
        }

        int careDeleted = 0;
        DateTimeOffset careCutoff = now - CareFiguresRetention;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int deleted = await _retention.PurgeCareFiguresAsync(organizationId, careCutoff, RecordBatchSize, ct).ConfigureAwait(false);
            careDeleted += deleted;
            if (deleted < RecordBatchSize)
            {
                break;
            }
        }

        // 3b. Recalled attachments whose grace has passed join the delete queue.
        DateTimeOffset recalledBefore = now - RecalledAttachmentGrace;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int promoted = await _retention.QueueRecalledAttachmentsAsync(organizationId, recalledBefore, now, _batchSize, ct).ConfigureAwait(false);
            queued += promoted;
            if (promoted < _batchSize)
            {
                break;
            }
        }

        // 3c. Profile pictures that nothing shows any more, or ever did, join the delete queue.
        DateTimeOffset committedBefore = now - UnusedProfilePictureGrace;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int unused = await _retention.QueueUnusedProfilePicturesAsync(organizationId, committedBefore, now, _batchSize, ct).ConfigureAwait(false);
            queued += unused;
            if (unused < _batchSize)
            {
                break;
            }
        }

        // 3d. Chat files that were uploaded and never stored in a message or a quick reply.
        queued += await this
            .QueueUnheldFilesAsync(organizationId, UnheldFileKind.ChatAttachment, UnsentChatAttachmentWindow, UnsentChatAttachmentGrace, now, ct)
            .ConfigureAwait(false);

        // 3e. Copies of customer media that never reached a message or a contact.
        queued += await this
            .QueueUnheldFilesAsync(organizationId, UnheldFileKind.CustomerMedia, UnheldCustomerMediaWindow, UnheldCustomerMediaGrace, now, ct)
            .ConfigureAwait(false);

        // 4. Queued stored objects.
        (int objectsDeleted, int objectsDeferred) = await this.DeleteQueuedObjectsAsync(organizationId, now, ct).ConfigureAwait(false);

        RetentionPassResult pass = new(tombstoned, queued, objectsDeleted, objectsDeferred, auditDeleted, sessionsDeleted, notificationsDeleted, careDeleted, announcementsDeleted);
        if (tombstoned + queued + objectsDeleted + auditDeleted + sessionsDeleted + notificationsDeleted + careDeleted + announcementsDeleted > 0)
        {
            _logger.RetentionPassCompleted(organizationId.Value, tombstoned, queued, objectsDeleted, auditDeleted, sessionsDeleted, notificationsDeleted, careDeleted);
        }

        if (objectsDeferred > 0)
        {
            _logger.RetentionObjectDeletionDeferred(organizationId.Value, objectsDeferred);
        }

        return pass;
    }

    private async Task<int> QueueUnheldFilesAsync(
        OrganizationId organizationId,
        UnheldFileKind kind,
        TimeSpan window,
        TimeSpan grace,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int queued = 0;
        for (int batch = 0; batch < _maxBatches; batch++)
        {
            int found = await _retention
                .QueueUnheldFilesAsync(organizationId, kind, now - window, now - grace, now, _batchSize, ct)
                .ConfigureAwait(false);
            queued += found;
            if (found < _batchSize)
            {
                break;
            }
        }

        return queued;
    }

    private async Task<(int Messages, int Objects)> PurgeClearedHistoryAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<ClearedHistoryRoom> rooms = await _retention.ListClearedHistoryRoomsAsync(organizationId, RoomsPerPass, ct).ConfigureAwait(false);
        int messages = 0;
        int objects = 0;
        int budget = _maxBatches;
        for (int i = 0; i < rooms.Count && budget > 0; i++)
        {
            ClearedHistoryRoom room = rooms[i];
            while (budget > 0)
            {
                budget--;
                TombstoneBatchResult result = await _retention
                    .TombstoneClearedMessagesAsync(organizationId, room.RoomId, room.PurgedBelowSeq, room.MinClearedBeforeSeq, now, _batchSize, ct)
                    .ConfigureAwait(false);
                messages += result.MessagesTombstoned;
                objects += result.ObjectsQueued;
                if (result.MessagesTombstoned < _batchSize)
                {
                    // Everything up to the minimum member watermark is now cleared; a full batch leaves the watermark alone so the
                    // next pass continues (tombstoned rows no longer match, so nothing is skipped or repeated).
                    await _retention.AdvanceRoomPurgeWatermarkAsync(organizationId, room.RoomId, room.MinClearedBeforeSeq, ct).ConfigureAwait(false);
                    break;
                }
            }
        }

        return (messages, objects);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing object must not stop deletion of the others; the failure is recorded and retried.")]
    private async Task<(int Deleted, int Deferred)> DeleteQueuedObjectsAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<PendingObjectDeletion> due = await _objects.ListObjectsPendingDeletionAsync(organizationId, now, ObjectsPerPass, ct).ConfigureAwait(false);
        if (_inspector is null)
        {
            return (0, due.Count);
        }

        List<StorageObjectId> confirmedIds = [];
        List<ObjectDeletionRetry> retries = [];
        for (int i = 0; i < due.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PendingObjectDeletion item = due[i];
            bool confirmed;
            try
            {
                // A blob still referenced by another live row (a forwarded clone) is kept; only this row is removed.
                confirmed = item.BlobShared
                    || await _inspector.DeleteAsync(organizationId, item.Id, item.ObjectKey, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                confirmed = false;
            }

            if (confirmed)
            {
                confirmedIds.Add(item.Id);
            }
            else
            {
                retries.Add(new ObjectDeletionRetry(item.Id, now + ObjectDeletionBackoff.Delay(item.Attempts + 1)));
            }
        }

        // Rows go only after every stored-object delete returned; the delete is idempotent, so a pass cancelled between the two steps
        // simply confirms again next time.
        int deleted = 0;
        if (confirmedIds.Count > 0)
        {
            deleted = await _objects.CompleteObjectDeletionsAsync(organizationId, confirmedIds, ct).ConfigureAwait(false);
        }

        int deferred = 0;
        if (retries.Count > 0)
        {
            await _objects.RecordObjectDeletionFailuresAsync(organizationId, retries, ct).ConfigureAwait(false);
            deferred = retries.Count;
        }

        return (deleted, deferred);
    }
}
