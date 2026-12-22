// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Handlers.Session;

internal sealed class ConnectionRegistry : IDisposable
{
    private static readonly IConnection[] s_noConnections = [];

    private readonly IConnectionHub _hub;
    private readonly Action<ulong>? _onConnectionRemoved;
    private readonly ConcurrentDictionary<ulong, ConnectionState> _states = new();
    private readonly Lock _indexGate = new();
    private readonly Dictionary<MemberKey, MemberConnections> _byMember = [];

    public ConnectionRegistry(IConnectionHub hub, Action<ulong>? onConnectionRemoved = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        _hub = hub;
        _onConnectionRemoved = onConnectionRemoved;
        _hub.ConnectionUnregistered += this.OnConnectionUnregistered;
    }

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

    public void BindPrincipal(IConnection connection, AuthenticatedPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principal);

        if (_states.TryGetValue(connection.ConnectionId, out ConnectionState? state))
        {
            lock (this._indexGate)
            {
                // Bind only while the registry still maps this connection id to this very state, so a bind racing
                // OnConnectionUnregistered cannot leave a stale index entry.
                if (_states.TryGetValue(connection.ConnectionId, out ConnectionState? current)
                    && ReferenceEquals(current, state))
                {
                    AuthenticatedPrincipal? previous = state.Principal;
                    if (previous is not null)
                    {
                        this.RemoveFromIndex(new MemberKey(previous.OrganizationId, previous.MemberId), state);
                    }

                    state.Principal = principal;
                    this.AddToIndex(new MemberKey(principal.OrganizationId, principal.MemberId), state);
                }
            }
        }

        connection.Level = principal.Permissions.AuthorityTier < PermissionLevel.GUEST
            ? PermissionLevel.GUEST
            : principal.Permissions.AuthorityTier;
        connection.UserId = principal.MemberId.Value.ToString("N");
    }

    public void UpdateMemberPermissions(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        PermissionLevel newLevel = permissions.AuthorityTier < PermissionLevel.GUEST
            ? PermissionLevel.GUEST
            : permissions.AuthorityTier;
        OrganizationRole summaryRole = permissions.ToSummaryRole();
        OrganizationCapabilities summaryCapabilities = permissions.ToSummaryCapabilities();

        lock (this._indexGate)
        {
            if (!this._byMember.TryGetValue(new MemberKey(organizationId, memberId), out MemberConnections? member))
            {
                return;
            }

            foreach (ConnectionState state in member.States)
            {
                AuthenticatedPrincipal? principal = state.Principal;
                if (principal is null)
                {
                    continue;
                }

                state.Principal = principal with
                {
                    Role = summaryRole,
                    Capabilities = summaryCapabilities,
                    Permissions = permissions,
                };

                if (!state.Connection.IsDisposed)
                {
                    state.Connection.Level = newLevel;
                }
            }
        }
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
            }

            if (!state.Connection.IsDisposed)
            {
                state.Connection.Level = PermissionLevel.ESTABLISHED;
                state.Connection.UserId = string.Empty;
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
    /// Returns the live connections of one member of one organization. The result is an immutable snapshot that is
    /// shared between callers and must be treated as read-only. Costs one dictionary lookup and no allocation.
    /// </summary>
    public IReadOnlyList<IConnection> FindConnectionsByMember(
        OrganizationId organizationId,
        MemberId memberId)
    {
        lock (this._indexGate)
        {
            return this._byMember.TryGetValue(new MemberKey(organizationId, memberId), out MemberConnections? member)
                ? member.Connections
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

    // Callers hold _indexGate. Copy-on-write: published arrays are never mutated.
    private void AddToIndex(MemberKey key, ConnectionState state)
    {
        if (!this._byMember.TryGetValue(key, out MemberConnections? existing))
        {
            this._byMember[key] = new MemberConnections([state], [state.Connection]);
            return;
        }

        int length = existing.States.Length;
        ConnectionState[] states = new ConnectionState[length + 1];
        IConnection[] connections = new IConnection[length + 1];
        Array.Copy(existing.States, states, length);
        Array.Copy(existing.Connections, connections, length);
        states[length] = state;
        connections[length] = state.Connection;
        this._byMember[key] = new MemberConnections(states, connections);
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
        this._byMember[key] = new MemberConnections(states, connections);
    }

    private readonly record struct MemberKey(OrganizationId OrganizationId, MemberId MemberId);

    private sealed class MemberConnections(ConnectionState[] states, IConnection[] connections)
    {
        public ConnectionState[] States { get; } = states;

        public IConnection[] Connections { get; } = connections;
    }
}
