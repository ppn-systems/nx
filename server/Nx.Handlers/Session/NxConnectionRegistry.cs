// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Handlers.Security;

namespace Nx.Handlers.Session;

internal sealed class NxConnectionRegistry : IDisposable
{
    private readonly IConnectionHub _hub;
    private readonly Action<ulong>? _onConnectionRemoved;
    private readonly ConcurrentDictionary<ulong, NxConnectionState> _states = new();

    public NxConnectionRegistry(IConnectionHub hub, Action<ulong>? onConnectionRemoved = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        _hub = hub;
        _onConnectionRemoved = onConnectionRemoved;
        _hub.ConnectionUnregistered += this.OnConnectionUnregistered;
    }

    public bool TryMarkNegotiated(IConnection connection, ClientPlatform platform, string build)
    {
        ArgumentNullException.ThrowIfNull(connection);

        NxConnectionState state = new()
        {
            ConnectionId = connection.ConnectionId,
            Connection = connection,
            ProtocolVersion = WireProtocol.Version,
            Platform = platform,
            Build = build ?? string.Empty,
        };

        return _states.TryAdd(connection.ConnectionId, state);
    }

    public bool HasNegotiated(ulong connectionId) => _states.ContainsKey(connectionId);

    public void BindPrincipal(IConnection connection, NxAuthenticatedPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principal);

        if (_states.TryGetValue(connection.ConnectionId, out NxConnectionState? state))
        {
            state.Principal = principal;
        }

        connection.Level = PermissionLevelMapper.ToNalixLevel(principal.Role, principal.Capabilities);
        connection.UserId = principal.MemberId.Value.ToString("N");
    }

    public bool TryGetPrincipal(ulong connectionId, out NxAuthenticatedPrincipal? principal)
    {
        if (_states.TryGetValue(connectionId, out NxConnectionState? state) && state.Principal is not null)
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
        out NxRequestContext requestContext)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (this.TryGetPrincipal(connection.ConnectionId, out NxAuthenticatedPrincipal? principal)
            && principal is not null)
        {
            requestContext = new NxRequestContext(
                principal.OrganizationId,
                principal.MemberId,
                principal.DeviceSessionId,
                principal.DeviceId,
                principal.Role,
                principal.Capabilities,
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
        if (_states.TryGetValue(connectionId, out NxConnectionState? state))
        {
            state.Principal = null;
            if (!state.Connection.IsDisposed)
            {
                state.Connection.Level = PermissionLevel.ESTABLISHED;
                state.Connection.UserId = string.Empty;
            }
        }
    }

    public IReadOnlyList<IConnection> FindConnectionsByDeviceSession(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId)
    {
        List<IConnection> matches = [];
        foreach (NxConnectionState state in _states.Values)
        {
            NxAuthenticatedPrincipal? principal = state.Principal;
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

    public IReadOnlyList<IConnection> FindConnectionsByMember(
        OrganizationId organizationId,
        MemberId memberId)
    {
        List<IConnection> matches = [];
        foreach (NxConnectionState state in _states.Values)
        {
            NxAuthenticatedPrincipal? principal = state.Principal;
            if (principal is not null
                && principal.OrganizationId == organizationId
                && principal.MemberId == memberId)
            {
                matches.Add(state.Connection);
            }
        }

        return matches;
    }

    public IReadOnlyList<IConnection> FindConnectionsByOrganization(OrganizationId organizationId)
    {
        List<IConnection> matches = [];
        foreach (NxConnectionState state in _states.Values)
        {
            NxAuthenticatedPrincipal? principal = state.Principal;
            if (principal is not null && principal.OrganizationId == organizationId)
            {
                matches.Add(state.Connection);
            }
        }

        return matches;
    }

    public void Dispose()
    {
        _hub.ConnectionUnregistered -= this.OnConnectionUnregistered;
        _states.Clear();
    }

    private void OnConnectionUnregistered(IConnection connection)
    {
        if (connection is null)
        {
            return;
        }

        _ = _states.TryRemove(connection.ConnectionId, out _);
        _onConnectionRemoved?.Invoke(connection.ConnectionId);
    }
}
