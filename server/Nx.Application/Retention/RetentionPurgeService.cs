// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;

namespace Nx.Application.Retention;

/// <summary>Counts of one organization purge pass (no identifiers, no content).</summary>
/// <param name="MessagesTombstoned">Messages whose body and attachment columns were cleared.</param>
/// <param name="ObjectsQueued">Attachment, unsent chat file, unheld customer media and unused profile picture objects queued for physical deletion.</param>
/// <param name="ObjectsDeleted">Queued objects confirmed deleted (row removed).</param>
/// <param name="ObjectsDeferred">
/// Rows the pass listed and did not delete (the deletion failed or was not attempted). This is not the length of the queue: due rows
/// past the last listed batch are not counted.
/// </param>
/// <param name="AuditRowsDeleted">Audit rows removed.</param>
/// <param name="DeviceSessionsDeleted">Device session rows removed.</param>
/// <param name="NotificationsDeleted">Push outbox rows removed.</param>
/// <param name="CareFiguresDeleted">Customer-care wait and counter rows removed.</param>
/// <param name="AnnouncementsDeleted">Ended announcements removed.</param>
/// <param name="ConnectorCommandsDeleted">Connector command rows, poll act rows and waiting marker changes removed.</param>
/// <param name="PushDevicesDeleted">Invalidated push registration rows removed.</param>
/// <param name="FriendRequestPeopleForgotten">Friend calls whose provider user id was emptied.</param>
/// <param name="StepsFailed">Steps that threw; when above zero the other counts cover only the work that was committed.</param>
public readonly record struct RetentionPassResult(
    int MessagesTombstoned,
    int ObjectsQueued,
    int ObjectsDeleted,
    int ObjectsDeferred,
    int AuditRowsDeleted,
    int DeviceSessionsDeleted,
    int NotificationsDeleted,
    int CareFiguresDeleted,
    int AnnouncementsDeleted,
    int ConnectorCommandsDeleted,
    int PushDevicesDeleted,
    int FriendRequestPeopleForgotten,
    int StepsFailed);

/// <summary>
/// Applies the retention policy: tombstones expired and cleared messages, queues unsent chat files, unheld customer media and unused profile pictures, deletes stored objects through a durable retry queue
/// (the row is removed only after the object is confirmed gone, or, while another row still uses the object, without deleting it), and ages out sign-in, audit, push outbox, connector command, waiting marker change and ended push registration records, and forgets the person of old friend calls. Organizations under legal hold
/// are skipped, and no queued object of a room under legal hold is deleted. Each step of an organization runs on its own, so a failing one does not stop the others.
/// Logs carry only the organization id, step and exception type names, and counts.
/// </summary>
public sealed class RetentionPurgeService
{
    /// <summary>Messages, audit rows and sessions handled per batch is configurable; this is the default message batch.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>Default cap on batches per phase and organization per pass.</summary>
    public const int DefaultMaxBatchesPerCall = 20;

    /// <summary>Audit rows and device sessions deleted per batch.</summary>
    public const int RecordBatchSize = 1000;

    /// <summary>
    /// Queued objects listed and deleted per batch. Legal holds are read with the listing, so a hold set during a batch is seen after at
    /// most this many deletions; a deletion that has begun is not taken back.
    /// </summary>
    public const int ObjectsPerBatch = 20;

    /// <summary>Deletions of stored objects that run side by side.</summary>
    public const int ObjectsSideBySide = 4;

    /// <summary>
    /// Failed deletions in a row after which the queued objects of an organization wait for the next pass. As many in a row across
    /// organizations also make the pass ask whether the store answers for the last of them. One silent answer can be about that
    /// object; the store counts as unreachable when as many again, of other organizations, fail and get no answer either.
    /// </summary>
    public const int FailuresInARow = 5;

    /// <summary>
    /// The time one organization has for its queued objects in a pass, so that the next one gets its turn. No deletion starts after it.
    /// </summary>
    public static readonly TimeSpan ObjectTimePerOrganization = TimeSpan.FromMinutes(5);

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

    /// <summary>
    /// How long a connector command is kept after it expired. Its result holds personal data (a phone number and greeting until it is
    /// carried out, then the name found), and no reader needs an older row: the realtime relay reads a row when it changes, a QR sign-in
    /// and a proxy check are read only while they run, and the name of a phone lookup is usable for minutes
    /// (<c>ChannelFriendRequestPolicy.LookupValidity</c>).
    /// </summary>
    internal static readonly TimeSpan ConnectorCommandRetention = TimeSpan.FromHours(24);

    /// <summary>How long a row of the ledger of poll acts is kept.</summary>
    internal static readonly TimeSpan PollActionRetention = TimeSpan.FromDays(90);

    /// <summary>
    /// How long a waiting change of a conversation marker is kept. A running connector takes one over within seconds. One
    /// that waited this long belongs to an account whose connector has not run since: it is removed, never sent to the
    /// platform and not reverted, so the value stays here until the next read of the platform overwrites it.
    /// </summary>
    internal static readonly TimeSpan MarkerPushRetention = TimeSpan.FromDays(7);

    /// <summary>
    /// How long a friend call keeps the provider user id of its person. The limits look back a day
    /// (<c>ChannelFriendRequestPolicy.Window</c>); withdrawing a sent request is the one call that reads an older id.
    /// </summary>
    internal static readonly TimeSpan FriendRequestPersonRetention = TimeSpan.FromDays(90);

    /// <summary>
    /// How long a push registration is kept after it was invalidated. Nothing reads it, and a device that registers again needs no old
    /// row; the days only help to look into a phone that gets no notification, as long as sent notifications are kept.
    /// </summary>
    internal static readonly TimeSpan InvalidatedPushDeviceRetention = TimeSpan.FromDays(7);

    /// <summary>How long the customer-care figures (figures about members at work) are kept.</summary>
    public static readonly TimeSpan CareFiguresRetention = TimeSpan.FromDays(400);

    // The purges of records that all run the same way: RecordBatchSize rows at a time, older than an age.
    private static readonly RecordPurge[] s_recordPurges =
    [
        new(
            RetentionStep.DeviceSessions,
            static policy => policy.SignInRecordRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeDeviceSessionsAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.SessionsDeleted += deleted),
        new(
            RetentionStep.AuditLog,
            static policy => policy.AuditRetention,
            static (store, organization, cutoff, signInCutoff, ct) => store.PurgeAuditLogAsync(organization, signInCutoff, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.AuditDeleted += deleted),

        // Ended announcements and their receipts are kept as long as the audit rows about them.
        new(
            RetentionStep.Announcements,
            static policy => policy.AuditRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeAnnouncementsAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.AnnouncementsDeleted += deleted),
        new(
            RetentionStep.NotificationOutbox,
            static _ => NotificationOutboxRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeNotificationOutboxAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.NotificationsDeleted += deleted),
        new(
            RetentionStep.ConnectorCommands,
            static _ => ConnectorCommandRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeConnectorCommandsAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.CommandsDeleted += deleted),

        // The ledger of poll acts holds ids only; it is kept longer than the commands it wrote, for the questions about a warning
        // from the provider. It counts with the commands.
        new(
            RetentionStep.PollActions,
            static _ => PollActionRetention,
            static (store, organization, cutoff, _, ct) => store.PurgePollActionsAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.CommandsDeleted += deleted),

        // A waiting marker change is a command to a connector in all but its table, and counts with them.
        new(
            RetentionStep.MarkerPushes,
            static _ => MarkerPushRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeMarkerPushesAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.CommandsDeleted += deleted),
        new(
            RetentionStep.FriendRequestPeople,
            static _ => FriendRequestPersonRetention,
            static (store, organization, cutoff, _, ct) => store.ForgetFriendRequestPeopleAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, changed) => counts.FriendPeopleForgotten += changed),
        new(
            RetentionStep.PushDevices,
            static _ => InvalidatedPushDeviceRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeInvalidatedPushDevicesAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.DevicesDeleted += deleted),
        new(
            RetentionStep.CareFigures,
            static _ => CareFiguresRetention,
            static (store, organization, cutoff, _, ct) => store.PurgeCareFiguresAsync(organization, cutoff, RecordBatchSize, ct),
            static (counts, deleted) => counts.CareDeleted += deleted),
    ];

    // Batches of queued objects are small: this many for each batch of the cap lets a pass delete as much per organization as the
    // other steps handle in batches of 100.
    private const int ObjectBatchMultiplier = 5;

    private readonly IRetentionStore _retention;
    private readonly IStorageObjectDeletionQueue _objects;
    private readonly IStoredObjectClient? _inspector;
    private readonly IRetentionPolicyProvider _policies;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly int _batchSize;
    private readonly int _maxBatches;

    /// <summary>Initializes a new <see cref="RetentionPurgeService"/>; a <see langword="null"/> <paramref name="inspector"/> defers object deletion.</summary>
    public RetentionPurgeService(
        IRetentionStore retention,
        IStorageObjectDeletionQueue objects,
        IStoredObjectClient? inspector,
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
        StoreReach store = new();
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
                _ = await this.PurgeOrganizationAsync(state.OrganizationId, store, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.RetentionOrganizationFailed(state.OrganizationId.Value, ex.GetType().Name);
            }
        }
    }

    /// <summary>Runs one pass for <paramref name="organizationId"/> (the caller has already excluded legal-hold organizations; every statement also enforces the hold).</summary>
    public Task<RetentionPassResult> PurgeOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
        => this.PurgeOrganizationAsync(organizationId, new StoreReach(), ct);

    private async Task<RetentionPassResult> PurgeOrganizationAsync(OrganizationId organizationId, StoreReach store, CancellationToken ct)
    {
        RetentionPolicy policy = await _policies.GetAsync(organizationId, ct).ConfigureAwait(false);
        DateTimeOffset now = _time.GetUtcNow();
        PassCounts counts = new();

        // 1. Disappearing messages past their grace.
        DateTimeOffset expiredBefore = now - policy.ExpiredMessageGrace;
        await this.RunStepAsync(organizationId, RetentionStep.ExpiredMessages, counts, () => this.RunBatchesAsync(_batchSize, async () =>
        {
            TombstoneBatchResult result = await _retention
                .TombstoneExpiredMessagesAsync(organizationId, expiredBefore, now, _batchSize, ct)
                .ConfigureAwait(false);
            counts.Tombstoned += result.MessagesTombstoned;
            counts.Queued += result.ObjectsQueued;
            return result.MessagesTombstoned;
        }), ct).ConfigureAwait(false);

        // 2. History every member has cleared (opt-in policy).
        if (policy.PurgeClearedHistory)
        {
            await this.RunStepAsync(
                organizationId,
                RetentionStep.ClearedHistory,
                counts,
                () => this.PurgeClearedHistoryAsync(organizationId, now, counts, ct),
                ct).ConfigureAwait(false);
        }

        // 3. Records past their age, in the order of the table.
        DateTimeOffset signInCutoff = now - policy.SignInRecordRetention;
        foreach (RecordPurge purge in s_recordPurges)
        {
            DateTimeOffset cutoff = now - purge.Age(policy);
            await this.RunStepAsync(organizationId, purge.Step, counts, () => this.RunBatchesAsync(RecordBatchSize, async () =>
            {
                int deleted = await purge.Delete(_retention, organizationId, cutoff, signInCutoff, ct).ConfigureAwait(false);
                purge.Count(counts, deleted);
                return deleted;
            }), ct).ConfigureAwait(false);
        }

        // 3b. Recalled attachments whose grace has passed join the delete queue.
        DateTimeOffset recalledBefore = now - RecalledAttachmentGrace;
        await this.RunStepAsync(organizationId, RetentionStep.RecalledAttachments, counts, () => this.RunBatchesAsync(_batchSize, async () =>
        {
            int promoted = await _retention.QueueRecalledAttachmentsAsync(organizationId, recalledBefore, now, _batchSize, ct).ConfigureAwait(false);
            counts.Queued += promoted;
            return promoted;
        }), ct).ConfigureAwait(false);

        // 3c. Profile pictures that nothing shows any more, or ever did, join the delete queue.
        DateTimeOffset committedBefore = now - UnusedProfilePictureGrace;
        await this.RunStepAsync(organizationId, RetentionStep.UnusedProfilePictures, counts, () => this.RunBatchesAsync(_batchSize, async () =>
        {
            int unused = await _retention.QueueUnusedProfilePicturesAsync(organizationId, committedBefore, now, _batchSize, ct).ConfigureAwait(false);
            counts.Queued += unused;
            return unused;
        }), ct).ConfigureAwait(false);

        // 3d. Chat files that were uploaded and never stored in a message or a quick reply.
        await this.RunStepAsync(
            organizationId,
            RetentionStep.UnsentChatFiles,
            counts,
            () => this.QueueUnheldFilesAsync(organizationId, UnheldFileKind.ChatAttachment, UnsentChatAttachmentWindow, UnsentChatAttachmentGrace, now, counts, ct),
            ct).ConfigureAwait(false);

        // 3e. Copies of customer media that never reached a message or a contact.
        await this.RunStepAsync(
            organizationId,
            RetentionStep.UnheldCustomerMedia,
            counts,
            () => this.QueueUnheldFilesAsync(organizationId, UnheldFileKind.CustomerMedia, UnheldCustomerMediaWindow, UnheldCustomerMediaGrace, now, counts, ct),
            ct).ConfigureAwait(false);

        // 4. Queued stored objects.
        await this.RunStepAsync(
            organizationId,
            RetentionStep.QueuedObjects,
            counts,
            () => this.DeleteQueuedObjectsAsync(organizationId, now, store, counts, ct),
            ct).ConfigureAwait(false);

        RetentionPassResult pass = counts.ToResult();
        if (pass.StepsFailed > 0)
        {
            _logger.RetentionPassIncomplete(organizationId.Value, pass.StepsFailed);
        }

        if (pass.MessagesTombstoned + pass.ObjectsQueued + pass.ObjectsDeleted + pass.AuditRowsDeleted + pass.DeviceSessionsDeleted
            + pass.NotificationsDeleted + pass.CareFiguresDeleted + pass.AnnouncementsDeleted + pass.ConnectorCommandsDeleted
            + pass.PushDevicesDeleted > 0)
        {
            _logger.RetentionPassCompleted(
                organizationId.Value,
                pass.MessagesTombstoned,
                pass.ObjectsQueued,
                pass.ObjectsDeleted,
                pass.AuditRowsDeleted,
                pass.DeviceSessionsDeleted,
                pass.NotificationsDeleted,
                pass.CareFiguresDeleted,
                pass.AnnouncementsDeleted,
                pass.ConnectorCommandsDeleted,
                pass.PushDevicesDeleted);
        }

        if (pass.FriendRequestPeopleForgotten > 0)
        {
            _logger.RetentionFriendRequestPeopleForgotten(organizationId.Value, pass.FriendRequestPeopleForgotten);
        }

        if (pass.ObjectsDeferred > 0)
        {
            _logger.RetentionObjectDeletionDeferred(organizationId.Value, pass.ObjectsDeferred);
        }

        return pass;
    }

    /// <summary>Runs one step; a failure is logged and counted, and only cancellation of the pass gets out.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing step must not stop the others; the failure is logged and counted.")]
    private async Task RunStepAsync(OrganizationId organizationId, RetentionStep step, PassCounts counts, Func<Task> run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await run().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            counts.StepsFailed++;
            _logger.RetentionStepFailed(organizationId.Value, step.ToString(), ex.GetType().Name);
        }
    }

    /// <summary>
    /// Runs batches until one comes back short of <paramref name="batchSize"/> or <paramref name="maxBatches"/> (the per-call cap when
    /// omitted) have run. Returns how many ran and whether the last one was short.
    /// </summary>
    private async Task<(int Batches, bool Drained)> RunBatchesAsync(int batchSize, Func<Task<int>> runBatch, int? maxBatches = null)
    {
        int limit = maxBatches ?? _maxBatches;
        for (int batch = 0; batch < limit; batch++)
        {
            if (await runBatch().ConfigureAwait(false) < batchSize)
            {
                return (batch + 1, true);
            }
        }

        return (limit, false);
    }

    private Task QueueUnheldFilesAsync(
        OrganizationId organizationId,
        UnheldFileKind kind,
        TimeSpan window,
        TimeSpan grace,
        DateTimeOffset now,
        PassCounts counts,
        CancellationToken ct)
        => this.RunBatchesAsync(_batchSize, async () =>
        {
            int found = await _retention
                .QueueUnheldFilesAsync(organizationId, kind, now - window, now - grace, now, _batchSize, ct)
                .ConfigureAwait(false);
            counts.Queued += found;
            return found;
        });

    private async Task PurgeClearedHistoryAsync(OrganizationId organizationId, DateTimeOffset now, PassCounts counts, CancellationToken ct)
    {
        IReadOnlyList<ClearedHistoryRoom> rooms = await _retention.ListClearedHistoryRoomsAsync(organizationId, RoomsPerPass, ct).ConfigureAwait(false);
        int budget = _maxBatches;
        for (int i = 0; i < rooms.Count && budget > 0; i++)
        {
            ClearedHistoryRoom room = rooms[i];
            (int batches, bool drained) = await this.RunBatchesAsync(
                _batchSize,
                async () =>
                {
                    TombstoneBatchResult result = await _retention
                        .TombstoneClearedMessagesAsync(organizationId, room.RoomId, room.PurgedBelowSeq, room.ErasableUpToSeq, now, _batchSize, ct)
                        .ConfigureAwait(false);
                    counts.Tombstoned += result.MessagesTombstoned;
                    counts.Queued += result.ObjectsQueued;
                    return result.MessagesTombstoned;
                },
                budget).ConfigureAwait(false);
            budget -= batches;
            if (drained)
            {
                // Everything up to the erasable position is now cleared; a full batch leaves the watermark alone so the
                // next pass continues (tombstoned rows no longer match, so nothing is skipped or repeated).
                await _retention.AdvanceRoomPurgeWatermarkAsync(organizationId, room.RoomId, room.ErasableUpToSeq, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Deletes what is due, batch by batch; an unreachable store ends this for every organization left in the pass.</summary>
    private async Task DeleteQueuedObjectsAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        StoreReach store,
        PassCounts counts,
        CancellationToken ct)
    {
        ObjectRun run = new(_time.GetTimestamp(), store);
        _ = await this.RunBatchesAsync(ObjectsPerBatch, async () =>
        {
            IReadOnlyList<PendingObjectDeletion> due = await _objects
                .ListObjectsPendingDeletionAsync(organizationId, now, ObjectsPerBatch, ct)
                .ConfigureAwait(false);
            if (_inspector is null || store.Unreachable)
            {
                counts.ObjectsDeferred = due.Count;
                return 0;
            }

            await this.DeleteBatchAsync(organizationId, _inspector, due, now, run, counts, ct).ConfigureAwait(false);

            // A run that has to stop answers like a short batch, so that no further one is listed.
            return this.MayDelete(run) ? due.Count : 0;
        }, _maxBatches * ObjectBatchMultiplier).ConfigureAwait(false);
    }

    private bool MayDelete(ObjectRun run)
        => !run.Store.Unreachable && run.Failures < FailuresInARow && _time.GetElapsedTime(run.StartedAt) < ObjectTimePerOrganization;

    private async Task DeleteBatchAsync(
        OrganizationId organizationId,
        IStoredObjectClient inspector,
        IReadOnlyList<PendingObjectDeletion> due,
        DateTimeOffset now,
        ObjectRun run,
        PassCounts counts,
        CancellationToken ct)
    {
        List<StorageObjectId> confirmedIds = [];
        List<ObjectDeletionRetry> retries = [];
        List<Task<(PendingObjectDeletion Item, bool Confirmed)>> running = new(ObjectsSideBySide);
        int next = 0;
        while (true)
        {
            while (running.Count < ObjectsSideBySide && next < due.Count && this.MayDelete(run))
            {
                ct.ThrowIfCancellationRequested();
                running.Add(DeleteObjectAsync(organizationId, inspector, due[next++], ct));
            }

            if (running.Count == 0)
            {
                break;
            }

            Task<(PendingObjectDeletion Item, bool Confirmed)> done = await Task.WhenAny(running).ConfigureAwait(false);
            _ = running.Remove(done);
            (PendingObjectDeletion item, bool confirmed) = await done.ConfigureAwait(false);
            if (confirmed)
            {
                confirmedIds.Add(item.Id);

                // A row whose blob is shared never asked the store, so it says nothing about it.
                if (!item.BlobShared)
                {
                    run.Failures = 0;
                    run.Store.Answered();
                }
            }
            else
            {
                retries.Add(new ObjectDeletionRetry(item.Id, now + ObjectDeletionBackoff.Delay(item.Attempts + 1)));
                run.Failures++;
                await this.JudgeStoreAsync(organizationId, inspector, item, run.Store, ct).ConfigureAwait(false);
            }
        }

        // Rows go only after every stored-object delete returned; the delete is idempotent, so a pass cancelled between the two steps
        // simply confirms again next time.
        if (confirmedIds.Count > 0)
        {
            counts.ObjectsDeleted += await _objects.CompleteObjectDeletionsAsync(organizationId, confirmedIds, ct).ConfigureAwait(false);
        }

        if (retries.Count > 0)
        {
            await _objects.RecordObjectDeletionFailuresAsync(organizationId, retries, ct).ConfigureAwait(false);
        }

        // What was not asked for keeps its due time and counts no attempt.
        counts.ObjectsDeferred += retries.Count + (due.Count - next);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing object must not stop deletion of the others; the failure is recorded and retried.")]
    private static async Task<(PendingObjectDeletion Item, bool Confirmed)> DeleteObjectAsync(
        OrganizationId organizationId,
        IStoredObjectClient inspector,
        PendingObjectDeletion item,
        CancellationToken ct)
    {
        try
        {
            // A blob still referenced by another live row (a forwarded clone) is kept; only this row is removed.
            return (item, item.BlobShared
                || await inspector.DeleteAsync(organizationId, item.Id, item.ObjectKey, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return (item, false);
        }
    }

    /// <summary>
    /// Counts a failed deletion against the store. A probe fails for one bad object as well as for a store that is gone, so the
    /// failures of one organization are never enough to call the store unreachable.
    /// </summary>
    private async Task JudgeStoreAsync(
        OrganizationId organizationId,
        IStoredObjectClient inspector,
        PendingObjectDeletion item,
        StoreReach store,
        CancellationToken ct)
    {
        if (store.Unreachable || store.SilentFor == organizationId || ++store.Failures < FailuresInARow)
        {
            return;
        }

        if (await IsReachableAsync(organizationId, inspector, item, ct).ConfigureAwait(false))
        {
            store.Answered();
        }
        else if (store.SilentFor is null)
        {
            store.SilentFor = organizationId;
            store.Failures = 0;
        }
        else
        {
            store.Unreachable = true;
            _logger.RetentionStoreGivenUp(organizationId.Value);
        }
    }

    /// <summary>Whether the store answers a probe for <paramref name="item"/>.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A probe that throws says the store cannot be reached.")]
    private static async Task<bool> IsReachableAsync(
        OrganizationId organizationId,
        IStoredObjectClient inspector,
        PendingObjectDeletion item,
        CancellationToken ct)
    {
        try
        {
            StoredObjectProbe probe = await inspector.ProbeAsync(organizationId, item.Id, item.ObjectKey, ct).ConfigureAwait(false);
            return probe.Status != StoredObjectProbeStatus.Unavailable;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return false;
        }
    }

    /// <summary>One purge of records older than an age; <c>Delete</c> takes the cutoff and the cutoff of sign-in records.</summary>
    private sealed record RecordPurge(
        RetentionStep Step,
        Func<RetentionPolicy, TimeSpan> Age,
        Func<IRetentionStore, OrganizationId, DateTimeOffset, DateTimeOffset, CancellationToken, Task<int>> Delete,
        Action<PassCounts, int> Count);

    /// <summary>What one pass knows about the store, across its organizations.</summary>
    private sealed class StoreReach
    {
        public int Failures;
        public OrganizationId? SilentFor;
        public bool Unreachable;

        public void Answered()
        {
            Failures = 0;
            SilentFor = null;
        }
    }

    /// <summary>The deletion of one organization's queued objects in one pass.</summary>
    private sealed class ObjectRun(long startedAt, StoreReach store)
    {
        public long StartedAt { get; } = startedAt;

        public StoreReach Store { get; } = store;

        public int Failures;
    }

    /// <summary>The running counts of one organization pass: what a batch committed stays counted when a later one fails.</summary>
    private sealed class PassCounts
    {
        public int Tombstoned;
        public int Queued;
        public int ObjectsDeleted;
        public int ObjectsDeferred;
        public int AuditDeleted;
        public int SessionsDeleted;
        public int NotificationsDeleted;
        public int CareDeleted;
        public int AnnouncementsDeleted;
        public int CommandsDeleted;
        public int DevicesDeleted;
        public int FriendPeopleForgotten;
        public int StepsFailed;

        public RetentionPassResult ToResult()
            => new(Tombstoned, Queued, ObjectsDeleted, ObjectsDeferred, AuditDeleted, SessionsDeleted, NotificationsDeleted, CareDeleted, AnnouncementsDeleted, CommandsDeleted, DevicesDeleted, FriendPeopleForgotten, StepsFailed);
    }
}
