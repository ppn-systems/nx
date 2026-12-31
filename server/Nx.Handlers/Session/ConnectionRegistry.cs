// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Session;

internal sealed class ConnectionRegistry : IDisposable
{
    private static readonly IConnection[] s_noConnections = [];

    private readonly IConnectionHub _hub;
    private readonly Action<ulong>? _onConnectionRemoved;
    private readonly ConcurrentDictionary<ulong, ConnectionState> _states = new();
    private readonly Lock _indexGate = new();
    private readonly Dictionary<MemberKey, MemberConnections> _byMember = [];

    // Guarded by _indexGate. The highest permission epoch applied for each member, connected or not: a connection bound
    // after a change must not take an older set from a notification that is still on its way.
    private readonly Dictionary<MemberKey, int> _appliedEpochs = [];

    // Guarded by _indexGate, so a bind and a revocation are seen in one order.
    private readonly AuthenticationJournal _journal;

    public ConnectionRegistry(IConnectionHub hub, Action<ulong>? onConnectionRemoved = null, AuthenticationJournal? journal = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        _hub = hub;
        _onConnectionRemoved = onConnectionRemoved;
        _journal = journal ?? new AuthenticationJournal(TimeProvider.System);
        _hub.ConnectionUnregistered += this.OnConnectionUnregistered;
    }

    /// <summary>Gets or sets where a refusal to bind is reported. Assigned once, while the host is composed.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    public bool TryMarkNegotiated(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        ConnectionState state = new()
        {
            Connection = connection,
        };

        return _states.TryAdd(connection.ConnectionId, state);
    }

    public bool TryGetAuthGate(ulong connectionId, out SemaphoreSlim gate)
    {
        if (_states.TryGetValue(connectionId, out ConnectionState? state))
        {
            gate = state.AuthGate;
            return true;
        }

        gate = null!;
        return false;
    }

    public bool HasNegotiated(ulong connectionId) => _states.ContainsKey(connectionId);

    /// <summary>Starts watching for what happens to a session before it is bound. Call before the session is read or written.</summary>
    public PendingAuthentication BeginAuthentication()
    {
        lock (this._indexGate)
        {
            return _journal.Begin();
        }
    }

    public void EndAuthentication(PendingAuthentication pending)
    {
        lock (this._indexGate)
        {
            _journal.End(pending);
        }
    }

    public void RecordRevocation(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        SessionRevokeReason reason)
    {
        lock (this._indexGate)
        {
            _journal.RecordRevocation(organizationId, memberId, sessionId, reason);
        }
    }

    public AuthenticationCheck CheckAuthentication(
        PendingAuthentication pending,
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId)
    {
        lock (this._indexGate)
        {
            return _journal.Check(pending, organizationId, memberId, sessionId);
        }
    }

    /// <summary>
    /// Binds <paramref name="principal"/> unless its session was revoked since <paramref name="pending"/> began, with the
    /// permissions as changed since then. One lock covers the check and the bind: a revocation either finds the bound
    /// connection or is found here.
    /// </summary>
    public AuthenticationCheck TryBindPrincipal(IConnection connection, AuthenticatedPrincipal principal, PendingAuthentication pending)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principal);

        AuthenticationCheck check;
        bool warn = false;
        lock (this._indexGate)
        {
            check = _journal.Check(pending, principal.OrganizationId, principal.MemberId, principal.DeviceSessionId);
            if (check.Verdict == AuthenticationVerdict.Live)
            {
                AuthenticatedPrincipal bound = check.Permissions is { } changed ? WithPermissions(principal, changed) : principal;
                this.BindPrincipal(connection, check.PasswordChanged ? bound with { MustChangePassword = false } : bound);
            }
            else if (check.Verdict == AuthenticationVerdict.Unknown)
            {
                warn = _journal.TryAcquireWarning(principal.OrganizationId);
            }
        }

        if (warn)
        {
            this.Logger.AuthenticationUnjudged(principal.OrganizationId.Value);
        }

        return check;
    }

    public void BindPrincipal(IConnection connection, AuthenticatedPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principal);

        lock (this._indexGate)
        {
            // Bind only while the registry still maps this connection id to a state, so a bind racing
            // OnConnectionUnregistered cannot leave a stale index entry.
            if (_states.TryGetValue(connection.ConnectionId, out ConnectionState? state))
            {
                AuthenticatedPrincipal? previous = state.Principal;
                if (previous is not null)
                {
                    this.RemoveFromIndex(new MemberKey(previous.OrganizationId, previous.MemberId), state);
                }

                state.Principal = principal;
                this.AddToIndex(new MemberKey(principal.OrganizationId, principal.MemberId), state);
            }

            connection.Level = LevelOf(principal.Permissions);
            connection.UserId = principal.MemberId.Value.ToString("N");
        }
    }

    /// <summary>
    /// Ends the password gate on every connection of the member, and on a sign-in that is still running, and returns the
    /// connections it held.
    /// </summary>
    public IReadOnlyList<IConnection> ReleasePasswordGate(OrganizationId organizationId, MemberId memberId)
    {
        lock (this._indexGate)
        {
            _journal.RecordPasswordChanged(organizationId, memberId);
            MemberKey key = new(organizationId, memberId);
            if (!this._byMember.TryGetValue(key, out MemberConnections? member))
            {
                return s_noConnections;
            }

            List<IConnection> released = [];
            foreach (ConnectionState state in member.States)
            {
                if (state.Principal is { MustChangePassword: true } principal)
                {
                    state.Principal = principal with { MustChangePassword = false };
                    released.Add(state.Connection);
                }
            }

            if (released.Count > 0)
            {
                this._byMember[key] = MemberConnections.Of(member.States, member.Connections);
            }

            return released;
        }
    }

    /// <summary>
    /// Applies <paramref name="permissions"/> to the member's connections unless a set with a higher epoch was applied
    /// already, and returns whether it did.
    /// </summary>
    public bool UpdateMemberPermissions(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions,
        int permissionEpoch)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        lock (this._indexGate)
        {
            MemberKey key = new(organizationId, memberId);
            if (this._appliedEpochs.TryGetValue(key, out int applied) && permissionEpoch < applied)
            {
                return false;
            }

            this._appliedEpochs[key] = permissionEpoch;
            _journal.RecordPermissions(organizationId, memberId, permissions, permissionEpoch);

            if (!this._byMember.TryGetValue(key, out MemberConnections? member))
            {
                return true;
            }

            foreach (ConnectionState state in member.States)
            {
                AuthenticatedPrincipal? principal = state.Principal;
                if (principal is null)
                {
                    continue;
                }

                state.Principal = WithPermissions(principal, permissions);

                if (!state.Connection.IsDisposed)
                {
                    state.Connection.Level = LevelOf(permissions);
                }
            }

            return true;
        }
    }

    /// <summary>
    /// The permissions the connection holds now and the latest epoch applied for its member, while it is signed in as that
    /// member.
    /// </summary>
    public bool TryGetAppliedPermissions(
        ulong connectionId,
        OrganizationId organizationId,
        MemberId memberId,
        [NotNullWhen(true)] out EffectivePermissionSet? permissions,
        out int permissionEpoch)
    {
        lock (this._indexGate)
        {
            if (_states.TryGetValue(connectionId, out ConnectionState? state)
                && state.Principal is { } principal
                && principal.OrganizationId == organizationId
                && principal.MemberId == memberId
                && this._appliedEpochs.TryGetValue(new MemberKey(organizationId, memberId), out permissionEpoch))
            {
                permissions = principal.Permissions;
                return true;
            }
        }

        permissions = null;
        permissionEpoch = 0;
        return false;
    }

    public bool TryGetPrincipal(ulong connectionId, out AuthenticatedPrincipal? principal)
    {
        if (_states.TryGetValue(connectionId, out ConnectionState? state) && state.Principal is not null)
        {
            principal = state.Principal;
            return true;
        }

        principal = null;
        return false;
    }

    public bool TryBuildRequestContext(
        IConnection connection,
        CancellationToken ct,
        out RequestContext requestContext)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (this.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
            && principal is not null)
        {
            requestContext = new RequestContext(
                principal.OrganizationId,
                principal.MemberId,
                principal.DeviceSessionId,
                principal.DeviceId,
                principal.Role,
                principal.Capabilities,
                principal.Permissions,
                principal.RevocationEpoch,
                connection.ConnectionId,
                ct);
            return true;
        }

        requestContext = default;
        return false;
    }

    public void ClearPrincipal(ulong connectionId)
    {
        if (_states.TryGetValue(connectionId, out ConnectionState? state))
        {
            lock (this._indexGate)
            {
                AuthenticatedPrincipal? previous = state.Principal;
                if (previous is not null)
                {
                    this.RemoveFromIndex(new MemberKey(previous.OrganizationId, previous.MemberId), state);
                }

                state.Principal = null;

                if (!state.Connection.IsDisposed)
                {
                    state.Connection.Level = PermissionLevel.ESTABLISHED;
                    state.Connection.UserId = string.Empty;
                }
            }
        }
    }

    /// <summary>Clears the principal only while the connection is still signed in with <paramref name="sessionId"/>.</summary>
    public bool TryClearPrincipal(ulong connectionId, DeviceSessionId sessionId)
    {
        lock (this._indexGate)
        {
            if (!_states.TryGetValue(connectionId, out ConnectionState? state) || state.Principal?.DeviceSessionId != sessionId)
            {
                return false;
            }

            this.ClearPrincipal(connectionId);
            return true;
        }
    }

    /// <summary>Lists the device sessions of all signed-in connections, each once.</summary>
    public IReadOnlyCollection<OpenSession> ListOpenSessions()
    {
        HashSet<OpenSession> sessions = [];
        lock (this._indexGate)
        {
            foreach (MemberConnections member in this._byMember.Values)
            {
                foreach (ConnectionState state in member.States)
                {
                    if (state.Principal is { } principal)
                    {
                        _ = sessions.Add(new OpenSession(principal.OrganizationId, principal.MemberId, principal.DeviceSessionId));
                    }
                }
            }
        }

        return sessions;
    }

    public IReadOnlyList<IConnection> FindConnectionsByDeviceSession(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId)
    {
        ConnectionState[] states;
        lock (this._indexGate)
        {
            if (!this._byMember.TryGetValue(new MemberKey(organizationId, memberId), out MemberConnections? member))
            {
                return s_noConnections;
            }

            states = member.States;
        }

        List<IConnection> matches = [];
        foreach (ConnectionState state in states)
        {
            AuthenticatedPrincipal? principal = state.Principal;
            if (principal is not null
                && principal.OrganizationId == organizationId
                && principal.MemberId == memberId
                && principal.DeviceSessionId == sessionId)
            {
                matches.Add(state.Connection);
            }
        }

        return matches;
    }

    /// <summary>
    /// Returns every live connection of one member of one organization, those held by the password gate too. Only for
    /// ending them: whatever is pushed to a member goes to <see cref="FindConnectionsByMember"/>.
    /// </summary>
    public IReadOnlyList<IConnection> FindAllConnectionsByMember(OrganizationId organizationId, MemberId memberId)
    {
        lock (this._indexGate)
        {
            return this._byMember.TryGetValue(new MemberKey(organizationId, memberId), out MemberConnections? member)
                ? member.Connections
                : s_noConnections;
        }
    }

    /// <summary>
    /// Returns the live connections of one member of one organization, without those that still have to change the
    /// password. The result is an immutable snapshot that is
    /// shared between callers and must be treated as read-only. Costs one dictionary lookup and no allocation.
    /// </summary>
    public IReadOnlyList<IConnection> FindConnectionsByMember(
        OrganizationId organizationId,
        MemberId memberId)
    {
        lock (this._indexGate)
        {
            return this._byMember.TryGetValue(new MemberKey(organizationId, memberId), out MemberConnections? member)
                ? member.Open
                : s_noConnections;
        }
    }

    public void Dispose()
    {
        _hub.ConnectionUnregistered -= this.OnConnectionUnregistered;
        lock (this._indexGate)
        {
            _states.Clear();
            this._byMember.Clear();
        }
    }

    private void OnConnectionUnregistered(IConnection connection)
    {
        if (connection is null)
        {
            return;
        }

        lock (this._indexGate)
        {
            if (_states.TryRemove(connection.ConnectionId, out ConnectionState? removed))
            {
                AuthenticatedPrincipal? principal = removed.Principal;
                if (principal is not null)
                {
                    this.RemoveFromIndex(new MemberKey(principal.OrganizationId, principal.MemberId), removed);
                }
            }
        }

        _onConnectionRemoved?.Invoke(connection.ConnectionId);
    }

    private static PermissionLevel LevelOf(EffectivePermissionSet permissions)
        => permissions.AuthorityTier < PermissionLevel.GUEST ? PermissionLevel.GUEST : permissions.AuthorityTier;

    private static AuthenticatedPrincipal WithPermissions(AuthenticatedPrincipal principal, EffectivePermissionSet permissions)
        => principal with
        {
            Role = permissions.ToSummaryRole(),
            Capabilities = permissions.ToSummaryCapabilities(),
            Permissions = permissions,
        };

    // Callers hold _indexGate. Copy-on-write: published arrays are never mutated.
    private void AddToIndex(MemberKey key, ConnectionState state)
    {
        if (!this._byMember.TryGetValue(key, out MemberConnections? existing))
        {
            this._byMember[key] = MemberConnections.Of([state], [state.Connection]);
            return;
        }

        int length = existing.States.Length;
        ConnectionState[] states = new ConnectionState[length + 1];
        IConnection[] connections = new IConnection[length + 1];
        Array.Copy(existing.States, states, length);
        Array.Copy(existing.Connections, connections, length);
        states[length] = state;
        connections[length] = state.Connection;
        this._byMember[key] = MemberConnections.Of(states, connections);
    }

    // Callers hold _indexGate.
    private void RemoveFromIndex(MemberKey key, ConnectionState state)
    {
        if (!this._byMember.TryGetValue(key, out MemberConnections? existing))
        {
            return;
        }

        int index = Array.IndexOf(existing.States, state);
        if (index < 0)
        {
            return;
        }

        int length = existing.States.Length;
        if (length == 1)
        {
            _ = this._byMember.Remove(key);
            return;
        }

        ConnectionState[] states = new ConnectionState[length - 1];
        IConnection[] connections = new IConnection[length - 1];
        Array.Copy(existing.States, 0, states, 0, index);
        Array.Copy(existing.States, index + 1, states, index, length - index - 1);
        Array.Copy(existing.Connections, 0, connections, 0, index);
        Array.Copy(existing.Connections, index + 1, connections, index, length - index - 1);
        this._byMember[key] = MemberConnections.Of(states, connections);
    }

    private readonly record struct MemberKey(OrganizationId OrganizationId, MemberId MemberId);

    private sealed class MemberConnections(ConnectionState[] states, IConnection[] connections, IConnection[] open)
    {
        public ConnectionState[] States { get; } = states;

        public IConnection[] Connections { get; } = connections;

        // Connections without those the password gate holds. The same array as Connections when it holds none.
        public IConnection[] Open { get; } = open;

        // Callers hold _indexGate. A principal gains the flag only when it is bound, which rebuilds the entry.
        public static MemberConnections Of(ConnectionState[] states, IConnection[] connections)
        {
            foreach (ConnectionState state in states)
            {
                if (state.Principal is { MustChangePassword: true })
                {
                    List<IConnection> open = [];
                    foreach (ConnectionState candidate in states)
                    {
                        if (candidate.Principal is not { MustChangePassword: true })
                        {
                            open.Add(candidate.Connection);
                        }
                    }

                    return new MemberConnections(states, connections, [.. open]);
                }
            }

            return new MemberConnections(states, connections, connections);
        }
    }
}
