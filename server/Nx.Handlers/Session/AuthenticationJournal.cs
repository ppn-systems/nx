// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Handlers.Session;

/// <summary>
/// Remembers the session revocations and permission changes that happen while a sign-in or resume is running, so that
/// one which lands after the session was committed and before the connection is bound is not lost. Nothing is kept when
/// no authentication is running. Entries are kept per organization, at most <see cref="DefaultMaxEntries"/> of each,
/// and for at most <see cref="MaxAge"/>; an authentication that may have missed one is judged
/// <see cref="AuthenticationVerdict.Unknown"/>. Not thread safe: <see cref="ConnectionRegistry"/> calls it under its lock.
/// </summary>
internal sealed class AuthenticationJournal
{
    /// <summary>The most entries kept for one organization.</summary>
    public const int DefaultMaxEntries = 4096;

    /// <summary>Longer than any sign-in or resume may run.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time;
    private readonly int _maxEntries;
    private readonly LinkedList<PendingAuthentication> _pending = new();
    private readonly Dictionary<OrganizationId, OrganizationEntries> _organizations = [];
    private readonly Dictionary<OrganizationId, long> _warned = [];
    private long _sequence;

    public AuthenticationJournal(TimeProvider time, int maxEntries = DefaultMaxEntries)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        _time = time;
        _maxEntries = maxEntries;
    }

    /// <summary>The number of entries held, over all organizations.</summary>
    public int Count
    {
        get
        {
            int count = 0;
            foreach (OrganizationEntries organization in _organizations.Values)
            {
                count += organization.Entries.Count;
            }

            return count;
        }
    }

    public PendingAuthentication Begin()
    {
        PendingAuthentication pending = new(++_sequence, _time.GetTimestamp());
        pending.Node = _pending.AddLast(pending);
        return pending;
    }

    public void End(PendingAuthentication pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Node?.List is not null)
        {
            _pending.Remove(pending.Node);
        }

        this.Prune();
    }

    public void RecordRevocation(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason)
        => this.Record(organizationId, new Entry(0, 0, memberId, sessionId, reason, null, 0));

    public void RecordPermissions(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch)
        => this.Record(organizationId, new Entry(0, 0, memberId, DeviceSessionId.Empty, default, permissions, permissionEpoch));

    public void RecordPasswordChanged(OrganizationId organizationId, MemberId memberId)
        => this.Record(organizationId, new Entry(0, 0, memberId, DeviceSessionId.Empty, default, null, 0) { PasswordChanged = true });

    /// <summary>What has happened to the session since <paramref name="pending"/> began.</summary>
    public AuthenticationCheck Check(PendingAuthentication pending, OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId)
    {
        ArgumentNullException.ThrowIfNull(pending);
        EffectivePermissionSet? permissions = null;
        bool passwordChanged = false;
        int epoch = int.MinValue;
        bool lost = _time.GetElapsedTime(pending.StartedAt) > MaxAge;
        if (_organizations.TryGetValue(organizationId, out OrganizationEntries? organization))
        {
            lost |= organization.DroppedThrough > pending.Sequence;
            foreach (Entry entry in organization.Entries)
            {
                if (entry.Sequence <= pending.Sequence || entry.MemberId != memberId)
                {
                    continue;
                }

                if (entry.PasswordChanged)
                {
                    passwordChanged = true;
                }
                else if (entry.Permissions is null)
                {
                    // An empty session id revokes every session of the member.
                    if (entry.SessionId.IsEmpty || entry.SessionId == sessionId)
                    {
                        return new AuthenticationCheck(AuthenticationVerdict.Revoked, entry.SessionId, entry.Reason, null);
                    }
                }
                else if (entry.PermissionEpoch >= epoch)
                {
                    permissions = entry.Permissions;
                    epoch = entry.PermissionEpoch;
                }
            }
        }

        return new AuthenticationCheck(lost ? AuthenticationVerdict.Unknown : AuthenticationVerdict.Live, default, default, permissions)
        {
            PasswordChanged = passwordChanged,
        };
    }

    /// <summary>Whether a refusal for <paramref name="organizationId"/> is to be logged: once per <see cref="MaxAge"/>.</summary>
    public bool TryAcquireWarning(OrganizationId organizationId)
    {
        if (_warned.TryGetValue(organizationId, out long last) && _time.GetElapsedTime(last) <= MaxAge)
        {
            return false;
        }

        _warned[organizationId] = _time.GetTimestamp();
        return true;
    }

    private void Record(OrganizationId organizationId, Entry entry)
    {
        this.Prune();
        if (_pending.Count == 0)
        {
            return;
        }

        if (!_organizations.TryGetValue(organizationId, out OrganizationEntries? organization))
        {
            organization = new OrganizationEntries();
            _organizations.Add(organizationId, organization);
        }

        organization.Entries.Enqueue(entry with { Sequence = ++_sequence, At = _time.GetTimestamp() });
        if (organization.Entries.Count > _maxEntries)
        {
            organization.DroppedThrough = organization.Entries.Dequeue().Sequence;
        }
    }

    // Drops what no running authentication can still ask about.
    private void Prune()
    {
        while (_pending.First is { } oldest && _time.GetElapsedTime(oldest.Value.StartedAt) > MaxAge)
        {
            _pending.RemoveFirst();
        }

        long floor = _pending.First?.Value.Sequence ?? _sequence;
        List<OrganizationId>? empty = null;
        foreach ((OrganizationId id, OrganizationEntries organization) in _organizations)
        {
            while (organization.Entries.TryPeek(out Entry head)
                && (head.Sequence <= floor || _time.GetElapsedTime(head.At) > MaxAge))
            {
                _ = organization.Entries.Dequeue();
            }

            if (organization.Entries.Count == 0 && organization.DroppedThrough <= floor)
            {
                (empty ??= []).Add(id);
            }
        }

        if (empty is not null)
        {
            foreach (OrganizationId id in empty)
            {
                _ = _organizations.Remove(id);
            }
        }
    }

    private readonly record struct Entry(
        long Sequence,
        long At,
        MemberId MemberId,
        DeviceSessionId SessionId,
        SessionRevokeReason Reason,
        EffectivePermissionSet? Permissions,
        int PermissionEpoch)
    {
        public bool PasswordChanged { get; init; }
    }

    private sealed class OrganizationEntries
    {
        public Queue<Entry> Entries { get; } = new();

        public long DroppedThrough { get; set; }
    }
}

/// <summary>One sign-in or resume that is running.</summary>
internal sealed class PendingAuthentication(long sequence, long startedAt)
{
    public long Sequence { get; } = sequence;

    public long StartedAt { get; } = startedAt;

    public LinkedListNode<PendingAuthentication>? Node { get; set; }
}

/// <summary>Whether a session that was just committed may still be bound to its connection.</summary>
internal enum AuthenticationVerdict
{
    /// <summary>Nothing ended it.</summary>
    Live,

    /// <summary>It was revoked while the authentication ran.</summary>
    Revoked,

    /// <summary>The journal no longer holds everything since the authentication began: try again.</summary>
    Unknown,
}

/// <summary>The verdict on one session.</summary>
/// <param name="Verdict">Whether it may be bound.</param>
/// <param name="RevokedSessionId">The session the revocation named; empty when it named the whole member.</param>
/// <param name="Reason">Why it was revoked.</param>
/// <param name="Permissions">The member's permissions, when they changed while the authentication ran.</param>
internal readonly record struct AuthenticationCheck(
    AuthenticationVerdict Verdict,
    DeviceSessionId RevokedSessionId,
    SessionRevokeReason Reason,
    EffectivePermissionSet? Permissions)
{
    /// <summary>Whether the member changed the password while the authentication ran.</summary>
    public bool PasswordChanged { get; init; }
}
