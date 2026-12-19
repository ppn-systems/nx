// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Server.TestDoubles;

/// <summary>In-memory <see cref="IDataSubjectStore"/> mirroring the SQL semantics (active-request idempotency, lease claim, audit-on-status-change).</summary>
public sealed class InMemoryDataSubjectStore : IDataSubjectStore
{
    private readonly Lock _gate = new();
    private readonly InMemoryIdentityStore? _identity;
    private readonly List<DataSubjectRequest> _requests = [];
    private readonly List<AuditLogEntry> _audits = [];
    private readonly HashSet<(OrganizationId Org, Guid Id)> _erasedMembers = [];
    private readonly HashSet<(OrganizationId Org, Guid Id)> _lastOwners = [];
    private readonly Dictionary<(OrganizationId Org, Guid Id), bool> _contacts = [];
    private readonly HashSet<OrganizationId> _legalHold = [];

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
    public async Task<DataSubjectSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        bool exists = _identity is not null && await _identity.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false) is not null;
        lock (_gate)
        {
            return new DataSubjectSubjectState(
                exists,
                _erasedMembers.Contains((organizationId, memberId.Value)),
                _lastOwners.Contains((organizationId, memberId.Value)));
        }
    }

    /// <inheritdoc />
    public Task<DataSubjectSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_contacts.TryGetValue((organizationId, contactId), out bool erased)
                ? new DataSubjectSubjectState(true, erased, false)
                : new DataSubjectSubjectState(false, false, false));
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
            Guid subject = request.SubjectMemberId?.Value ?? request.SubjectContactId ?? Guid.Empty;
            DataSubjectRequest? active = _requests.FirstOrDefault(r =>
                r.OrganizationId == request.OrganizationId
                && r.Kind == request.Kind
                && (r.SubjectMemberId?.Value ?? r.SubjectContactId ?? Guid.Empty) == subject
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
                StartedAt = due.StartedAt ?? nowUtc,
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

            bool changed = _requests[index].Status != request.Status;
            _requests[index] = request;
            if (changed && audit is not null)
            {
                _audits.Add(audit);
            }

            return Task.FromResult(changed);
        }
    }
}
