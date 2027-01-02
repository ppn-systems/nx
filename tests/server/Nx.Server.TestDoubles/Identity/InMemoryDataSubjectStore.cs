// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Storage;

namespace Nx.Server.TestDoubles.Identity;

/// <summary>In-memory implementation of all four data-subject ports (request store, state reader, export reader, erasure store) mirroring the SQL semantics (active-request idempotency, lease claim, audit-on-status-change, export reads and erasure phases with one-shot fault injection).</summary>
public sealed class InMemoryDataSubjectStore : IDataSubjectRequestStore, IDataSubjectStateReader, IDataSubjectExportReader, IDataSubjectErasureStore
{
    private readonly Lock _gate = new();
    private readonly InMemoryIdentityStore? _identity;
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportQuickReply Reply)> _quickReplies = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportDealPipeline Pipeline)> _dealPipelines = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportAnnouncement Row)> _announcements = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportPollVote Row)> _pollVotes = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportPoll Row)> _createdPolls = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportAnnouncementReceipt Row)> _announcementReceipts = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportBoardItem Row)> _boardItems = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportFriendRequest Row)> _friendRequests = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportConversationLabel Row)> _conversationLabels = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportReaction Row)> _reactions = [];
    private readonly Dictionary<(Type Row, OrganizationId Organization, Guid Subject), List<object>> _exportRows = [];
    private readonly List<string> _writtenSectionReads = [];
    private readonly List<DataSubjectRequest> _requests = [];
    private readonly List<AuditLogEntry> _audits = [];
    private readonly HashSet<(OrganizationId Organization, Guid Id)> _erasedMembers = [];
    private readonly HashSet<(OrganizationId Organization, Guid Id)> _lastOwners = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Id), bool> _contacts = [];
    private readonly HashSet<OrganizationId> _legalHold = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), DataSubjectExportProfile> _profiles = [];
    private readonly List<(OrganizationId Organization, Guid Member, DataSubjectExportMessage Message)> _messages = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DataSubjectExportMembership>> _memberships = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DataSubjectExportAttachment>> _attachments = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DataSubjectExportAuditEvent>> _auditEvents = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DataSubjectExportAck>> _acks = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DataSubjectExportSession>> _sessions = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), List<DeviceSessionId>> _activeSessions = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), int> _relations = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Member), int> _membershipCounts = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Contact), int> _inbound = [];
    private readonly List<InMemoryStoredObject> _objects = [];
    private readonly Dictionary<string, Exception> _faults = [];
    private readonly Dictionary<string, int> _faultSkips = [];
    private readonly List<GroupMessageRow> _groupMessages = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Account, bool IsGroup), Guid> _groupConversations = [];
    private readonly Dictionary<Guid, long> _groupConversationSeq = [];
    private readonly List<GroupMentionRow> _groupMentions = [];

    private sealed record GroupMentionRow(
        OrganizationId Organization,
        Guid Account,
        bool IsGroup,
        Guid ConversationId,
        long Seq,
        Guid MessageId,
        short Ordinal,
        string ProviderUserId,
        int Offset,
        int Length);

    private sealed record GroupMessageRow(
        OrganizationId Organization,
        Guid Account,
        bool IsGroup,
        Guid ConversationId,
        long Seq,
        Guid MessageId,
        string ProviderUserId,
        string? DisplayName,
        string Body,
        Guid? AttachmentObjectId,
        DateTimeOffset CreatedAt,
        DateTimeOffset? RecalledAt,
        IReadOnlyList<string> PollOptions,
        DateTimeOffset? AttachmentRemovedAt = null);

    private readonly Dictionary<(OrganizationId OrganizationId, Guid ContactId), Guid> _mergedContacts = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ContactId), ContactExportSeed> _contactExports = [];

    /// <summary>Initializes the store; <paramref name="identity"/> (optional) supplies member existence.</summary>
    public InMemoryDataSubjectStore(InMemoryIdentityStore? identity = null)
        => _identity = identity;

    /// <summary>Gets a snapshot of the audit rows written through this store.</summary>
    public IReadOnlyList<AuditLogEntry> Audits
    {
        get
        {
            lock (_gate)
            {
                return [.. _audits];
            }
        }
    }

    /// <summary>Gets a snapshot of every request row.</summary>
    public IReadOnlyList<DataSubjectRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Marks a member as erased (<c>member.erased_at</c> set).</summary>
    public void MarkMemberErased(OrganizationId organizationId, MemberId memberId)
    {
        lock (_gate)
        {
            _ = _erasedMembers.Add((organizationId, memberId.Value));
        }
    }

    /// <summary>Marks a member as the last active owner.</summary>
    public void MarkLastActiveOwner(OrganizationId organizationId, MemberId memberId)
    {
        lock (_gate)
        {
            _ = _lastOwners.Add((organizationId, memberId.Value));
        }
    }

    /// <summary>Registers a customer contact (and whether it is already erased).</summary>
    public void AddContact(OrganizationId organizationId, Guid contactId, bool erased = false)
    {
        lock (_gate)
        {
            _contacts[(organizationId, contactId)] = erased;
        }
    }

    /// <summary>Sets the organization-level legal hold.</summary>
    public void SetLegalHold(OrganizationId organizationId, bool hold)
    {
        lock (_gate)
        {
            _ = hold ? _legalHold.Add(organizationId) : _legalHold.Remove(organizationId);
        }
    }

    /// <inheritdoc />
    public async Task<DataSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        bool exists = _identity is not null && await _identity.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false) is not null;
        lock (_gate)
        {
            return new DataSubjectState(
                exists,
                _erasedMembers.Contains((organizationId, memberId.Value)),
                _lastOwners.Contains((organizationId, memberId.Value))
                    || _identity?.IsLastPermanentOwner(organizationId, memberId, nowUtc) == true);
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_contacts.TryGetValue((organizationId, contactId), out bool erased)
                ? new DataSubjectState(true, erased, false)
                : new DataSubjectState(false, false, false));
        }
    }

    /// <inheritdoc />
    public Task<bool> IsMemberErasedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_erasedMembers.Contains((organizationId, memberId.Value)));
        }
    }

    /// <inheritdoc />
    public Task<bool> IsOrganizationOnLegalHoldAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_legalHold.Contains(organizationId));
        }
    }

    /// <inheritdoc />
    public Task<(Guid RequestId, bool Created)> InsertAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            Guid subject = request.SubjectMemberId?.Value ?? request.SubjectContactId ?? request.SubjectChannelAccountId ?? Guid.Empty;
            string providerId = request.SubjectProviderUserId ?? string.Empty;
            DataSubjectRequest? active = _requests.FirstOrDefault(r =>
                r.OrganizationId == request.OrganizationId
                && r.Kind == request.Kind
                && (r.SubjectMemberId?.Value ?? r.SubjectContactId ?? r.SubjectChannelAccountId ?? Guid.Empty) == subject
                && (r.SubjectProviderUserId ?? string.Empty) == providerId
                && r.Status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running);
            if (request.Status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running && active is not null)
            {
                return Task.FromResult((active.Id, false));
            }

            _requests.Add(request);
            if (audit is not null)
            {
                _audits.Add(audit);
            }

            return Task.FromResult((request.Id, true));
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectRequest?> GetAsync(OrganizationId organizationId, Guid requestId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_requests.FirstOrDefault(r => r.OrganizationId == organizationId && r.Id == requestId));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectRequest>> ListAsync(OrganizationId organizationId, int limit, Guid beforeRequestId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IEnumerable<DataSubjectRequest> query = _requests
                .Where(r => r.OrganizationId == organizationId)
                .OrderByDescending(static r => r.RequestedAt)
                .ThenByDescending(static r => r.Id);
            if (beforeRequestId != Guid.Empty)
            {
                DataSubjectRequest? cursor = _requests.FirstOrDefault(r => r.OrganizationId == organizationId && r.Id == beforeRequestId);
                if (cursor is not null)
                {
                    query = query.Where(r => r.RequestedAt < cursor.RequestedAt
                        || (r.RequestedAt == cursor.RequestedAt && r.Id.CompareTo(cursor.Id) < 0));
                }
            }

            return Task.FromResult<IReadOnlyList<DataSubjectRequest>>([.. query.Take(limit)]);
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectRequest?> ClaimNextAsync(OrganizationId organizationId, DateTimeOffset nowUtc, DateTimeOffset leaseUntil, CancellationToken ct = default)
    {
        lock (_gate)
        {
            DataSubjectRequest? due = _requests
                .Where(r => r.OrganizationId == organizationId
                    && ((r.Status == DataSubjectRequestStatus.Queued && r.NextAttemptAt <= nowUtc)
                        || (r.Status == DataSubjectRequestStatus.Running && r.LockedUntil < nowUtc)))
                .OrderBy(static r => r.DueAt)
                .ThenBy(static r => r.Id)
                .FirstOrDefault();
            if (due is null)
            {
                return Task.FromResult<DataSubjectRequest?>(null);
            }

            DataSubjectRequest claimed = due with
            {
                Status = DataSubjectRequestStatus.Running,
                LockedUntil = leaseUntil,
                Attempts = (short)(due.Attempts + 1),
            };
            _requests[_requests.IndexOf(due)] = claimed;
            return Task.FromResult<DataSubjectRequest?>(claimed);
        }
    }

    /// <inheritdoc />
    public Task<bool> SaveAsync(DataSubjectRequest request, AuditLogEntry? audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            int index = _requests.FindIndex(r => r.OrganizationId == request.OrganizationId && r.Id == request.Id);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            DataSubjectRequestStatus previous = _requests[index].Status;
            bool previousTerminal = previous is not (DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running);

            // Compare-and-set, same rule as the Postgres store: a terminal request only moves Completed to Expired, and the phase
            // never moves backwards.
            if (previousTerminal && !(previous == DataSubjectRequestStatus.Completed && request.Status == DataSubjectRequestStatus.Expired))
            {
                return Task.FromResult(false);
            }

            request = request with { Phase = Math.Max(_requests[index].Phase, request.Phase) };

            // Same as the SQL: the raw group-sender provider id survives a terminal status only for a completed erasure.
            if (request.Status is not (DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running)
                && !(request.Kind == DataSubjectRequestKind.GroupSenderErasure && request.Status == DataSubjectRequestStatus.Completed))
            {
                request = request with { SubjectProviderUserId = null };
            }

            bool changed = previous != request.Status;
            _requests[index] = request;
            if (changed && audit is not null)
            {
                _audits.Add(audit);
            }

            return Task.FromResult(changed);
        }
    }

    /// <inheritdoc />
    public Task ClearReplayIdentifiersAsync(OrganizationId organizationId, DateTimeOffset completedUpToUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            for (int i = 0; i < _requests.Count; i++)
            {
                DataSubjectRequest r = _requests[i];
                if (r.OrganizationId == organizationId
                    && r.Kind == DataSubjectRequestKind.GroupSenderErasure
                    && r.Status == DataSubjectRequestStatus.Completed
                    && r.CompletedAt <= completedUpToUtc)
                {
                    _requests[i] = r with { SubjectProviderUserId = null };
                }
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Gets how many times phase 1 of member erasure ran.</summary>
    public int ScrubMemberCalls { get; private set; }

    /// <summary>Gets how many relation-delete batches ran.</summary>
    public int RelationBatchCalls { get; private set; }

    /// <summary>Gets how many times avatar and cover objects were queued.</summary>
    public int ProfileObjectCalls { get; private set; }

    /// <summary>Gets how many times phase 1 of contact erasure ran.</summary>
    public int ScrubContactCalls { get; private set; }

    /// <summary>Gets the number of inbound customer messages blanked so far.</summary>
    public int BlankedInboundMessages { get; private set; }

    /// <summary>Gets a snapshot of the tracked storage objects.</summary>
    public IReadOnlyList<InMemoryStoredObject> Objects
    {
        get
        {
            lock (_gate)
            {
                return [.. _objects];
            }
        }
    }

    /// <summary>Seeds the exported profile of a member (also registers the member as existing for export reads).</summary>
    public void SeedProfile(OrganizationId organizationId, DataSubjectExportProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_gate)
        {
            _profiles[(organizationId, profile.MemberId)] = profile;
        }
    }

    /// <summary>Seeds authored messages of a member.</summary>
    public void SeedMessages(OrganizationId organizationId, MemberId memberId, IEnumerable<DataSubjectExportMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        lock (_gate)
        {
            foreach (DataSubjectExportMessage message in messages)
            {
                _messages.Add((organizationId, memberId.Value, message));
            }
        }
    }

    /// <summary>Seeds the other export sections of a member.</summary>
    public void SeedSections(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<DataSubjectExportMembership>? memberships = null,
        IReadOnlyList<DataSubjectExportAttachment>? attachments = null,
        IReadOnlyList<DataSubjectExportAuditEvent>? auditEvents = null,
        IReadOnlyList<DataSubjectExportAck>? acks = null,
        IReadOnlyList<DataSubjectExportSession>? sessions = null)
    {
        lock (_gate)
        {
            (OrganizationId, Guid) key = (organizationId, memberId.Value);
            _memberships[key] = [.. memberships ?? []];
            _attachments[key] = [.. attachments ?? []];
            _auditEvents[key] = [.. auditEvents ?? []];
            _acks[key] = [.. acks ?? []];
            _sessions[key] = [.. sessions ?? []];
        }
    }

    /// <summary>Seeds not-yet-revoked device sessions that phase 1 will report as revoked.</summary>
    public void SeedActiveSessions(OrganizationId organizationId, MemberId memberId, params DeviceSessionId[] sessionIds)
    {
        lock (_gate)
        {
            _activeSessions[(organizationId, memberId.Value)] = [.. sessionIds];
        }
    }

    /// <summary>Seeds relation rows (friendships, requests, invitations, labels, outbox) of a member.</summary>
    public void SeedRelations(OrganizationId organizationId, MemberId memberId, int count)
    {
        lock (_gate)
        {
            _relations[(organizationId, memberId.Value)] = count;
        }
    }

    /// <summary>Seeds the number of inbound (customer-authored) messages of a contact that still hold content.</summary>
    public void SeedInboundMessages(OrganizationId organizationId, Guid contactId, int count)
    {
        lock (_gate)
        {
            _inbound[(organizationId, contactId)] = count;
        }
    }

    /// <summary>Seeds a tracked storage object.</summary>
    public void SeedObject(OrganizationId organizationId, StorageObjectId objectId, StorageObjectPurpose purpose, MemberId? uploader, StorageObjectStatus status = StorageObjectStatus.Committed)
    {
        lock (_gate)
        {
            _objects.Add(new InMemoryStoredObject(organizationId, objectId, purpose, uploader, status));
        }
    }

    /// <summary>Makes the call of <paramref name="operation"/> after <paramref name="skipCalls"/> successful ones throw <paramref name="fault"/> once (operations: scrub, relations, objects, contact-scrub, contact-blank, complete-export, group-anonymise, group-mention-anonymise).</summary>
    public void FailNext(string operation, Exception fault, int skipCalls = 0)
    {
        ArgumentNullException.ThrowIfNull(fault);
        lock (_gate)
        {
            _faults[operation] = fault;
            _faultSkips[operation] = skipCalls;
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectExportProfile?> GetExportProfileAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_profiles.TryGetValue((organizationId, memberId.Value), out DataSubjectExportProfile? profile) ? profile : null);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMembership>> ListExportMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportMembership>>(this.Section(_memberships, organizationId, memberId));

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMessage>> ListExportMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<DataSubjectExportMessage> page =
            [
                .. _messages
                    .Where(m => m.Organization == organizationId && m.Member == memberId.Value)
                    .Select(static m => m.Message)
                    .Where(m => m.CreatedAt > afterCreatedAt || (m.CreatedAt == afterCreatedAt && m.MessageId.CompareTo(afterMessageId) > 0))
                    .OrderBy(static m => m.CreatedAt)
                    .ThenBy(static m => m.MessageId)
                    .Take(limit),
            ];
            return Task.FromResult(page);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAttachment>> ListExportAttachmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAttachment>>(this.Section(_attachments, organizationId, memberId));

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAuditEvent>> ListExportAuditEventsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAuditEvent>>(this.Section(_auditEvents, organizationId, memberId));

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAck>> ListExportAcknowledgementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAck>>(this.Section(_acks, organizationId, memberId));

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAnsweredWait>> ListExportAnsweredWaitsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAnsweredWait>>([]);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportReplyCount>> ListExportReplyCountsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportReplyCount>>([]);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportSession>> ListExportSessionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportSession>>(this.Section(_sessions, organizationId, memberId));

    /// <inheritdoc />
    public Task EnsureExportObjectAsync(StorageObjectRecord pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        lock (_gate)
        {
            _ = _objects.RemoveAll(o => o.OrganizationId == pending.OrganizationId && o.Id == pending.Id);
            _objects.Add(new InMemoryStoredObject(pending.OrganizationId, pending.Id, StorageObjectPurpose.DataExport, pending.UploaderId, StorageObjectStatus.Pending));
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> CompleteExportAsync(DataSubjectRequest completed, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(completed);
        lock (_gate)
        {
            this.ThrowIfFaulted("complete-export");
            if (completed.ResultObjectId is { } objectId)
            {
                int index = _objects.FindIndex(o => o.OrganizationId == completed.OrganizationId && o.Id == objectId);
                if (index >= 0)
                {
                    _objects[index] = _objects[index] with { Status = StorageObjectStatus.Committed };
                }
            }
        }

        return this.SaveAsync(completed, audit, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectRequest>> ListExpiredExportsAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<DataSubjectRequest> expired =
            [
                .. _requests
                    .Where(r => r.OrganizationId == organizationId
                        && r.Kind is DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.ContactExport
                        && r.Status == DataSubjectRequestStatus.Completed
                        && r.ExpiresAt <= nowUtc)
                    .OrderBy(static r => r.ExpiresAt)
                    .Take(limit),
            ];
            return Task.FromResult(expired);
        }
    }

    /// <inheritdoc />
    public Task<bool> QueueObjectDeletionAsync(OrganizationId organizationId, StorageObjectId objectId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            int index = _objects.FindIndex(o => o.OrganizationId == organizationId && o.Id == objectId);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            _objects[index] = _objects[index] with { Status = StorageObjectStatus.PendingDelete };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectMemberScrub> ScrubMemberAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, byte revokeReason, Func<Guid, Guid, AuditLogEntry> staffFileDeleted, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("scrub");
            if (_identity?.TryEraseMember(organizationId, memberId, nowUtc) == false)
            {
                return Task.FromResult(new DataSubjectMemberScrub(true, []));
            }

            this.ScrubMemberCalls++;
            _ = _erasedMembers.Add((organizationId, memberId.Value));
            for (int i = 0; i < _requests.Count; i++)
            {
                DataSubjectRequest r = _requests[i];
                if (r.OrganizationId != organizationId || r.Kind != DataSubjectRequestKind.Export || r.SubjectMemberId != memberId)
                {
                    continue;
                }

                StorageObjectId exportObject = r.ResultObjectId ?? new StorageObjectId(r.Id);
                int objectIndex = _objects.FindIndex(o => o.OrganizationId == organizationId && o.Id == exportObject && o.Purpose == StorageObjectPurpose.DataExport);
                if (objectIndex >= 0)
                {
                    _objects[objectIndex] = _objects[objectIndex] with { Status = StorageObjectStatus.PendingDelete };
                }

                _requests[i] = r.Status switch
                {
                    DataSubjectRequestStatus.Completed => r with { Status = DataSubjectRequestStatus.Expired, LockedUntil = null },
                    DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running
                        => r with { Status = DataSubjectRequestStatus.Failed, LockedUntil = null, FailureCode = (byte)DataSubjectFailureCode.Cancelled },
                    DataSubjectRequestStatus.Failed or DataSubjectRequestStatus.Expired or DataSubjectRequestStatus.Blocked => r,
                    _ => r,
                };
            }

            (OrganizationId, Guid) key = (organizationId, memberId.Value);
            IReadOnlyList<DeviceSessionId> revoked = _activeSessions.TryGetValue(key, out List<DeviceSessionId>? active) ? [.. active] : [];
            _ = _activeSessions.Remove(key);
            return Task.FromResult(new DataSubjectMemberScrub(false, revoked));
        }
    }

    /// <summary>Seeds one row of an export section that has no shape of its own here; the subject is a member or a contact.</summary>
    public void SeedExportRow<T>(OrganizationId organizationId, Guid subjectId, T row)
        where T : class
    {
        lock (_gate)
        {
            if (!_exportRows.TryGetValue((typeof(T), organizationId, subjectId), out List<object>? rows))
            {
                _exportRows[(typeof(T), organizationId, subjectId)] = rows = [];
            }

            rows.Add(row);
        }
    }

    // One page is every row: a second read, after a cursor, finds nothing.
    private Task<IReadOnlyList<T>> ExportRows<T>(OrganizationId organizationId, bool firstPage, params Guid[] subjectIds)
        where T : class
    {
        lock (_gate)
        {
            List<T> result = [];
            for (int i = 0; firstPage && i < subjectIds.Length; i++)
            {
                if (_exportRows.TryGetValue((typeof(T), organizationId, subjectIds[i]), out List<object>? rows))
                {
                    result.AddRange(rows.Cast<T>());
                }
            }

            return Task.FromResult<IReadOnlyList<T>>(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportFriendship>> ListExportFriendshipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportFriendship>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportRoomInvitation>> ListExportRoomInvitationsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportRoomInvitation>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportDevice>> ListExportDevicesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportDevice>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportOrganizationUnit>> ListExportOrganizationUnitsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportOrganizationUnit>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPipelineMembership>> ListExportPipelineMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportPipelineMembership>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAgentAvailability>> ListExportAgentAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportAgentAvailability>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAgentPlace>> ListExportAgentPlacesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportAgentPlace>(organizationId, true, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMention>> ListExportMentionsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset afterCreatedAt, Guid afterRoomId, long afterSeq, int limit, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportMention>(organizationId, afterRoomId == Guid.Empty, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportHiddenMessage>> ListExportHiddenMessagesAsync(OrganizationId organizationId, MemberId memberId, Guid afterMessageId, int limit, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportHiddenMessage>(organizationId, afterMessageId == Guid.Empty, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportConversationRead>> ListExportConversationReadsAsync(OrganizationId organizationId, MemberId memberId, Guid afterConversationId, int limit, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportConversationRead>(organizationId, afterConversationId == Guid.Empty, memberId.Value);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactDealStep>> ListExportContactDealStepsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterDealId, Guid afterStepId, int limit, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportContactDealStep>(organizationId, afterDealId == Guid.Empty, contactIds ?? []);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactMerge>> ListExportContactMergesAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportContactMerge>(organizationId, true, contactIds ?? []);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactRequest>> ListExportContactRequestsAsync(OrganizationId organizationId, Guid[] contactIds, Guid currentRequestId, CancellationToken ct = default)
        => this.ExportRows<DataSubjectExportContactRequest>(organizationId, true, contactIds ?? []);

    /// <summary>Seeds a vote of a member in a poll.</summary>
    public void SeedPollVote(OrganizationId organizationId, MemberId memberId, DataSubjectExportPollVote vote)
    {
        lock (_gate)
        {
            _pollVotes.Add((organizationId, memberId.Value, vote));
        }
    }

    /// <summary>Seeds a poll the member created.</summary>
    public void SeedCreatedPoll(OrganizationId organizationId, MemberId memberId, DataSubjectExportPoll poll)
    {
        lock (_gate)
        {
            _createdPolls.Add((organizationId, memberId.Value, poll));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPollVote>> ListExportPollVotesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportPollVote>>(
                [.. _pollVotes.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPoll>> ListExportPollsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportPoll>>(
                [.. _createdPolls.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <summary>Gets or sets the list handed out as the reactions, as it is, so that a test can watch it being read.</summary>
    public IReadOnlyList<DataSubjectExportReaction>? ReactionsAsGiven { get; set; }

    /// <summary>Gets which of the four lists of the member's own writing were read, by manifest section name.</summary>
    public IReadOnlyList<string> WrittenSectionReads
    {
        get
        {
            lock (_gate)
            {
                return [.. _writtenSectionReads];
            }
        }
    }

    /// <summary>Seeds a board item the member created.</summary>
    public void SeedBoardItem(OrganizationId organizationId, MemberId memberId, DataSubjectExportBoardItem item)
    {
        lock (_gate)
        {
            _boardItems.Add((organizationId, memberId.Value, item));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportBoardItem>> ListExportBoardItemsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _writtenSectionReads.Add("boardItems");
            return Task.FromResult<IReadOnlyList<DataSubjectExportBoardItem>>(
                [.. _boardItems.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <summary>Seeds a friend request of the member.</summary>
    public void SeedFriendRequest(OrganizationId organizationId, MemberId memberId, DataSubjectExportFriendRequest request)
    {
        lock (_gate)
        {
            _friendRequests.Add((organizationId, memberId.Value, request));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPollAction>> ListExportPollActionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _writtenSectionReads.Add("channelPollActions");
            return Task.FromResult<IReadOnlyList<DataSubjectExportPollAction>>([]);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportFriendRequest>> ListExportFriendRequestsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _writtenSectionReads.Add("friendRequests");
            return Task.FromResult<IReadOnlyList<DataSubjectExportFriendRequest>>(
                [.. _friendRequests.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <summary>Seeds a conversation label of the member.</summary>
    public void SeedConversationLabel(OrganizationId organizationId, MemberId memberId, DataSubjectExportConversationLabel label)
    {
        lock (_gate)
        {
            _conversationLabels.Add((organizationId, memberId.Value, label));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportConversationLabel>> ListExportConversationLabelsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _writtenSectionReads.Add("conversationLabels");
            return Task.FromResult<IReadOnlyList<DataSubjectExportConversationLabel>>(
                [.. _conversationLabels.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <summary>Seeds a reaction of the member.</summary>
    public void SeedReaction(OrganizationId organizationId, MemberId memberId, DataSubjectExportReaction reaction)
    {
        lock (_gate)
        {
            _reactions.Add((organizationId, memberId.Value, reaction));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportReaction>> ListExportReactionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _writtenSectionReads.Add("reactions");
            return Task.FromResult<IReadOnlyList<DataSubjectExportReaction>>(
                this.ReactionsAsGiven ?? [.. _reactions.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);
        }
    }

    /// <summary>Seeds a personal quick reply of a member.</summary>
    public void SeedAnnouncement(OrganizationId organizationId, MemberId memberId, DataSubjectExportAnnouncement announcement, DataSubjectExportAnnouncementReceipt receipt)
    {
        _announcements.Add((organizationId, memberId.Value, announcement));
        _announcementReceipts.Add((organizationId, memberId.Value, receipt));
    }

    public Task<IReadOnlyList<DataSubjectExportAnnouncement>> ListExportAnnouncementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAnnouncement>>(
            [.. _announcements.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);

    public Task<IReadOnlyList<DataSubjectExportAnnouncementReceipt>> ListExportAnnouncementReceiptsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportAnnouncementReceipt>>(
            [.. _announcementReceipts.Where(r => r.Organization == organizationId && r.Member == memberId.Value).Select(static r => r.Row)]);

    public void SeedDealPipeline(OrganizationId organizationId, MemberId memberId, DataSubjectExportDealPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        lock (_gate)
        {
            _dealPipelines.Add((organizationId, memberId.Value, pipeline));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportDealPipeline>> ListExportDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportDealPipeline>>(
                [.. _dealPipelines.Where(p => p.Organization == organizationId && p.Member == memberId.Value).Select(static p => p.Pipeline)]);
        }
    }

    /// <inheritdoc />
    public Task ReleaseMemberDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("dealPipelines");
            _ = _dealPipelines.RemoveAll(p => p.Organization == organizationId && p.Member == memberId.Value);
        }

        return Task.CompletedTask;
    }

    public void SeedQuickReply(OrganizationId organizationId, MemberId memberId, DataSubjectExportQuickReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        lock (_gate)
        {
            _quickReplies.Add((organizationId, memberId.Value, reply));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportQuickReply>> ListExportQuickRepliesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportQuickReply>>(
                [.. _quickReplies.Where(q => q.Organization == organizationId && q.Member == memberId.Value).Select(static q => q.Reply)]);
        }
    }

    /// <inheritdoc />
    public Task<int> DeleteMemberQuickRepliesBatchAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("quickReplies");
            List<(OrganizationId Organization, Guid Member, DataSubjectExportQuickReply Reply)> batch =
                [.. _quickReplies.Where(q => q.Organization == organizationId && q.Member == memberId.Value).Take(limit)];
            foreach ((OrganizationId Organization, Guid Member, DataSubjectExportQuickReply Reply) row in batch)
            {
                _ = _quickReplies.Remove(row);
            }

            // Messages and the remaining replies keep an object alive, as in PostgreSQL.
            HashSet<Guid> referenced =
            [
                .. _quickReplies.Where(q => q.Organization == organizationId).SelectMany(static q => q.Reply.AttachmentObjectIds),
                .. _messages.Where(m => m.Organization == organizationId && m.Message.AttachmentObjectId is not null).Select(static m => m.Message.AttachmentObjectId!.Value),
                .. _groupMessages.Where(m => m.Organization == organizationId && m.AttachmentObjectId is not null).Select(static m => m.AttachmentObjectId!.Value),
            ];
            HashSet<Guid> released = [.. batch.SelectMany(static q => q.Reply.AttachmentObjectIds).Where(id => !referenced.Contains(id))];
            for (int i = 0; i < _objects.Count; i++)
            {
                InMemoryStoredObject o = _objects[i];
                if (o.OrganizationId == organizationId
                    && o.Purpose == StorageObjectPurpose.ChatAttachment
                    && o.Status is StorageObjectStatus.Pending or StorageObjectStatus.Committed
                    && released.Contains(o.Id.Value))
                {
                    _objects[i] = o with { Status = StorageObjectStatus.PendingDelete };
                }
            }

            return Task.FromResult(batch.Count);
        }
    }

    /// <inheritdoc />
    public Task<int> DeleteMemberRelationsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("relations");
            this.RelationBatchCalls++;
            (OrganizationId, Guid) key = (organizationId, memberId.Value);
            int remaining = _relations.TryGetValue(key, out int count) ? count : 0;
            int deleted = Math.Min(limit, remaining);
            _relations[key] = remaining - deleted;
            return Task.FromResult(deleted);
        }
    }

    /// <summary>Gets how many membership-removal batches ran.</summary>
    public int OrganizationUnitBatchCalls { get; private set; }

    /// <summary>Seeds the number of organization unit assignments the member still holds.</summary>
    public void SeedOrganizationUnitAssignments(OrganizationId organizationId, MemberId memberId, int count)
    {
        lock (_gate)
        {
            _membershipCounts[(organizationId, memberId.Value)] = count;
        }
    }

    /// <summary>Gets the number of organization unit assignments still held by the member.</summary>
    public int OrganizationUnitAssignmentsRemaining(OrganizationId organizationId, MemberId memberId)
    {
        lock (_gate)
        {
            return _membershipCounts.TryGetValue((organizationId, memberId.Value), out int count) ? count : 0;
        }
    }

    /// <inheritdoc />
    public Task<int> RemoveMemberOrganizationUnitAssignmentsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("organizationUnits");
            this.OrganizationUnitBatchCalls++;
            (OrganizationId, Guid) key = (organizationId, memberId.Value);
            int remaining = _membershipCounts.TryGetValue(key, out int count) ? count : 0;
            int removed = Math.Min(limit, remaining);
            _membershipCounts[key] = remaining - removed;
            return Task.FromResult(removed);
        }
    }

    /// <inheritdoc />
    public Task<int> QueueMemberProfileObjectsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("objects");
            this.ProfileObjectCalls++;
            int queued = 0;
            for (int i = 0; i < _objects.Count; i++)
            {
                InMemoryStoredObject o = _objects[i];
                if (o.OrganizationId == organizationId
                    && o.Uploader == memberId
                    && o.Purpose is StorageObjectPurpose.UserAvatar or StorageObjectPurpose.UserCover
                    && o.Status is StorageObjectStatus.Pending or StorageObjectStatus.Committed)
                {
                    _objects[i] = o with { Status = StorageObjectStatus.PendingDelete };
                    queued++;
                }
            }

            return Task.FromResult(queued);
        }
    }

    /// <inheritdoc />
    public Task ScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("contact-scrub");
            this.ScrubContactCalls++;
            _contacts[(organizationId, contactId)] = true;
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    public Task<int> BlankInboundMessagesBatchAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("contact-blank");
            (OrganizationId, Guid) key = (organizationId, contactId);
            int remaining = _inbound.TryGetValue(key, out int count) ? count : 0;
            int blanked = Math.Min(limit, remaining);
            _inbound[key] = remaining - blanked;
            this.BlankedInboundMessages += blanked;
            return Task.FromResult(blanked);
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectState> GetGroupSenderStateAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            bool exists = _groupMessages.Any(m => m.Organization == organizationId
                && m.Account == channelAccountId
                && m.IsGroup
                && string.Equals(m.ProviderUserId, providerUserId, StringComparison.Ordinal));
            return Task.FromResult(new DataSubjectState(exists, false, false));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportGroupMessage>> ListGroupSenderMessagesAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<DataSubjectExportGroupMessage> page = [.. _groupMessages
                .Where(m => m.Organization == organizationId
                    && m.Account == channelAccountId
                    && m.IsGroup
                    && string.Equals(m.ProviderUserId, providerUserId, StringComparison.Ordinal)
                    && (m.CreatedAt > afterCreatedAt || (m.CreatedAt == afterCreatedAt && m.MessageId.CompareTo(afterMessageId) > 0)))
                .OrderBy(static m => m.CreatedAt)
                .ThenBy(static m => m.MessageId)
                .Take(limit)
                .Select(static m => new DataSubjectExportGroupMessage(
                    m.MessageId,
                    m.ConversationId,
                    m.Seq,
                    m.CreatedAt,
                    m.RecalledAt,
                    m.Body,
                    m.DisplayName,
                    m.AttachmentObjectId,
                    m.AttachmentObjectId is null ? string.Empty : "attachment.bin",
                    m.AttachmentObjectId is null ? string.Empty : "application/octet-stream",
                    m.AttachmentObjectId is null ? 0 : 10,
                    m.PollOptions,
                    m.AttachmentRemovedAt))];
            return Task.FromResult(page);
        }
    }

    /// <inheritdoc />
    public Task<int> AnonymiseGroupSenderBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("group-anonymise");
            List<int> victims = [];
            for (int i = 0; i < _groupMessages.Count && victims.Count < limit; i++)
            {
                GroupMessageRow m = _groupMessages[i];
                if (m.Organization == organizationId
                    && m.Account == channelAccountId
                    && m.IsGroup
                    && string.Equals(m.ProviderUserId, providerUserId, StringComparison.Ordinal))
                {
                    victims.Add(i);
                }
            }

            // Identity only: body and attachment are never part of the update.
            foreach (int index in victims)
            {
                _groupMessages[index] = _groupMessages[index] with { ProviderUserId = pseudonym, DisplayName = null };
            }

            return Task.FromResult(victims.Count);
        }
    }

    /// <inheritdoc />
    public Task<int> AnonymiseGroupMentionBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            this.ThrowIfFaulted("group-mention-anonymise");
            List<int> victims = [];
            for (int i = 0; i < _groupMentions.Count && victims.Count < limit; i++)
            {
                GroupMentionRow m = _groupMentions[i];
                if (m.Organization == organizationId
                    && m.Account == channelAccountId
                    && m.IsGroup
                    && string.Equals(m.ProviderUserId, providerUserId, StringComparison.Ordinal))
                {
                    victims.Add(i);
                }
            }

            foreach (int index in victims)
            {
                _groupMentions[index] = _groupMentions[index] with { ProviderUserId = pseudonym };
            }

            return Task.FromResult(victims.Count);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportGroupMention>> ListGroupMentionsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        Guid afterMessageId,
        short afterOrdinal,
        int limit,
        CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<DataSubjectExportGroupMention> page = [.. _groupMentions
                .Where(m => m.Organization == organizationId
                    && m.Account == channelAccountId
                    && m.IsGroup
                    && string.Equals(m.ProviderUserId, providerUserId, StringComparison.Ordinal)
                    && (m.MessageId.CompareTo(afterMessageId) > 0 || (m.MessageId == afterMessageId && m.Ordinal > afterOrdinal)))
                .OrderBy(static m => m.MessageId)
                .ThenBy(static m => m.Ordinal)
                .Take(limit)
                .Select(static m => new DataSubjectExportGroupMention(m.MessageId, m.ConversationId, m.Seq, m.Ordinal, m.Offset, m.Length))];
            return Task.FromResult(page);
        }
    }

    /// <summary>Seeds one outbound @mention row of an existing group message (see <see cref="SeedGroupMessage"/>).</summary>
    public void SeedGroupMention(OrganizationId organizationId, Guid channelAccountId, bool isGroup, Guid conversationId, long seq, Guid messageId, short ordinal, string providerUserId, int offset, int length)
    {
        lock (_gate)
        {
            _groupMentions.Add(new GroupMentionRow(organizationId, channelAccountId, isGroup, conversationId, seq, messageId, ordinal, providerUserId, offset, length));
        }
    }

    /// <summary>Gets the stored @mention rows of one organization as (provider user id, offset, length), in seeding order.</summary>
    public IReadOnlyList<(string ProviderUserId, int Offset, int Length)> GroupMentions(OrganizationId organizationId)
    {
        lock (_gate)
        {
            return [.. _groupMentions.Where(m => m.Organization == organizationId).Select(static m => (m.ProviderUserId, m.Offset, m.Length))];
        }
    }

    /// <summary>
    /// Seeds one omnichannel message. Without <paramref name="conversationId"/> the message joins the single conversation of its
    /// (organization, account, group-or-direct) combination. Returns the message id.
    /// </summary>
    public Guid SeedGroupMessage(
        OrganizationId organizationId,
        Guid channelAccountId,
        bool isGroup,
        string providerUserId,
        string displayName,
        string body,
        DateTimeOffset createdAt,
        Guid? attachmentObjectId = null,
        Guid? conversationId = null,
        DateTimeOffset? recalledAt = null,
        IReadOnlyList<string>? pollOptions = null,
        DateTimeOffset? attachmentRemovedAt = null)
    {
        lock (_gate)
        {
            Guid conversation = conversationId ?? (_groupConversations.TryGetValue((organizationId, channelAccountId, isGroup), out Guid known)
                ? known
                : _groupConversations[(organizationId, channelAccountId, isGroup)] = Guid.CreateVersion7());
            long seq = _groupConversationSeq.TryGetValue(conversation, out long last) ? last + 1 : 1;
            _groupConversationSeq[conversation] = seq;
            Guid id = Guid.CreateVersion7();
            _groupMessages.Add(new GroupMessageRow(organizationId, channelAccountId, isGroup, conversation, seq, id, providerUserId, displayName, body, attachmentObjectId, createdAt, recalledAt, pollOptions ?? [], attachmentRemovedAt));
            return id;
        }
    }

    /// <summary>Gets the stored omnichannel messages of one organization (for assertions on rows that must stay untouched).</summary>
    public IReadOnlyList<(string ProviderUserId, string? DisplayName, string Body, Guid? AttachmentObjectId, Guid ConversationId, long Seq)> GroupMessages(OrganizationId organizationId)
    {
        lock (_gate)
        {
            return [.. _groupMessages
                .Where(m => m.Organization == organizationId)
                .OrderBy(static m => m.ConversationId)
                .ThenBy(static m => m.Seq)
                .Select(static m => (m.ProviderUserId, m.DisplayName, m.Body, m.AttachmentObjectId, m.ConversationId, m.Seq))];
        }
    }

    private List<T> Section<T>(Dictionary<(OrganizationId Organization, Guid Member), List<T>> source, OrganizationId organizationId, MemberId memberId)
    {
        lock (_gate)
        {
            return source.TryGetValue((organizationId, memberId.Value), out List<T>? rows) ? [.. rows] : [];
        }
    }

    private void ThrowIfFaulted(string operation)
    {
        if (_faultSkips.TryGetValue(operation, out int skip) && skip > 0)
        {
            _faultSkips[operation] = skip - 1;
            return;
        }

        if (_faults.Remove(operation, out Exception? fault))
        {
            _ = _faultSkips.Remove(operation);
            throw fault;
        }
    }

    /// <summary>Marks <paramref name="contactId"/> as merged into <paramref name="rootId"/>.</summary>
    public void MergeContact(OrganizationId organizationId, Guid contactId, Guid rootId)
    {
        lock (_gate)
        {
            _mergedContacts[(organizationId, contactId)] = rootId;
        }
    }

    /// <inheritdoc />
    public Task<Guid> GetContactMergeRootAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_mergedContacts.TryGetValue((organizationId, contactId), out Guid root) ? root : contactId);
        }
    }

    /// <summary>Seeds the export of one customer: its rows, direct conversations and messages.</summary>
    public void SeedContactExport(
        OrganizationId organizationId,
        Guid contactId,
        IReadOnlyList<DataSubjectExportContact> contacts,
        IReadOnlyList<DataSubjectExportContactConversation> conversations,
        IReadOnlyList<DataSubjectExportContactMessage> messages)
    {
        lock (_gate)
        {
            _contactExports[(organizationId, contactId)] = new ContactExportSeed(contacts, conversations, messages);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContact>> ListExportContactsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Guid root = _mergedContacts.TryGetValue((organizationId, contactId), out Guid into) ? into : contactId;
            return Task.FromResult(_contactExports.TryGetValue((organizationId, root), out ContactExportSeed seeded) ? seeded.Contacts : []);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactIdentity>> ListExportContactIdentitiesAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactIdentity>>([]);

    /// <summary>Gets or sets what happens while an export is being built, before its conversations are read.</summary>
    public Action? BeforeContactExportConversations { get; set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactConversation>> ListExportContactConversationsAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default)
    {
        this.BeforeContactExportConversations?.Invoke();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportContactConversation>>(
                [.. _contactExports.Where(e => e.Key.OrganizationId == organizationId && contactIds.Contains(e.Key.ContactId)).SelectMany(e => e.Value.Conversations)]);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactMessage>> ListExportContactMessagesAsync(
        OrganizationId organizationId,
        Guid[] conversationIds,
        bool internalNotes,
        Guid afterConversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DataSubjectExportContactMessage>>(
            [
                .. _contactExports.Where(e => e.Key.OrganizationId == organizationId)
                    .SelectMany(e => e.Value.Messages)
                    .Where(m => conversationIds.Contains(m.ConversationId) && m.Direction == 3 == internalNotes)
                    .Where(m => m.ConversationId.CompareTo(afterConversationId) > 0 || (m.ConversationId == afterConversationId && m.Seq > afterSeq))
                    .OrderBy(m => m.ConversationId)
                    .ThenBy(m => m.Seq)
                    .Take(limit),
            ]);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactAttachment>> ListExportContactAttachmentsAsync(
        OrganizationId organizationId,
        Guid[] conversationIds,
        Guid afterConversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactAttachment>>([]);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactTag>> ListExportContactTagsAsync(OrganizationId organizationId, Guid[] conversationIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactTag>>([]);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactDeal>> ListExportContactDealsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterDealId, int limit, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactDeal>>([]);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactFollowUp>> ListExportContactFollowUpsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterFollowUpId, int limit, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactFollowUp>>([]);

    public Task<IReadOnlyList<DataSubjectExportContactFriendRequest>> ListExportContactFriendRequestsAsync(OrganizationId organizationId, Guid[] conversationIds, Guid afterConversationId, long afterSeq, int limit, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DataSubjectExportContactFriendRequest>>([]);

    private readonly record struct ContactExportSeed(
        IReadOnlyList<DataSubjectExportContact> Contacts,
        IReadOnlyList<DataSubjectExportContactConversation> Conversations,
        IReadOnlyList<DataSubjectExportContactMessage> Messages);
}

/// <summary>A tracked storage object of <see cref="InMemoryDataSubjectStore"/>.</summary>
public sealed record InMemoryStoredObject(
    OrganizationId OrganizationId,
    StorageObjectId Id,
    StorageObjectPurpose Purpose,
    MemberId? Uploader,
    StorageObjectStatus Status);
