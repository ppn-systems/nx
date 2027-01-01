// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

// Recording doubles for Nalix connection types: NSubstitute set-up of ValueTask members and the borrowed buffer lease are intentional.
#pragma warning disable CA2012, NALIX039

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Datagrams;
using Nalix.Runtime.Groups;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using NSubstitute;

namespace Nx.Host.Tests.Realtime;

/// <summary>One packet delivered to a connection (opcode and raw bytes only).</summary>
internal sealed record SentPacket(ushort OpCode, byte[] Bytes);

/// <summary>One multicast request seen by the recording broadcaster.</summary>
internal sealed record Multicast(string Group, ushort OpCode, byte[] Bytes, bool Except);

/// <summary>Recording stand-in for a Nalix connection bound to an authenticated principal.</summary>
internal sealed class TestConnection
{
    private readonly Lock _gate = new();
    private readonly List<SentPacket> _received = [];
    private readonly List<string> _disconnects = [];

    public TestConnection(IConnection connection, ulong id, OrganizationId organizationId, MemberId memberId)
    {
        this.Connection = connection;
        this.Id = id;
        this.OrganizationId = organizationId;
        this.MemberId = memberId;
    }

    public IConnection Connection { get; }

    public ulong Id { get; }

    public OrganizationId OrganizationId { get; }

    public MemberId MemberId { get; }

    public volatile bool ThrowOnSend;

    /// <summary>Gets or sets what a send throws; null lets it through unless <see cref="ThrowOnSend"/> is set.</summary>
    public Exception? SendError { get; set; }

    /// <summary>Gets or sets what a send waits for after it was recorded; null lets it end at once.</summary>
    public Task? SendGate { get; set; }

    public IReadOnlyList<SentPacket> Received
    {
        get
        {
            lock (_gate)
            {
                return [.. _received];
            }
        }
    }

    public IReadOnlyList<string> Disconnects
    {
        get
        {
            lock (_gate)
            {
                return [.. _disconnects];
            }
        }
    }

    public IReadOnlyList<ushort> OpCodes => [.. this.Received.Select(p => p.OpCode)];

    internal void Record(SentPacket packet)
    {
        lock (_gate)
        {
            _received.Add(packet);
        }
    }

    internal void RecordDisconnect(string reason)
    {
        lock (_gate)
        {
            _disconnects.Add(reason);
        }
    }
}

/// <summary>
/// Broadcaster double. Multicasts are recorded as (group, opcode) and delivered to the real
/// <see cref="InMemoryGroupStore"/> members, so group membership is what decides recipients.
/// </summary>
internal sealed class RecordingBroadcaster : IConnectionBroadcaster
{
    private readonly Lock _gate = new();
    private readonly List<Multicast> _multicasts = [];
    private readonly RealtimeTestKit _kit;

    public RecordingBroadcaster(RealtimeTestKit kit) => _kit = kit;

    public bool ThrowOnMulticast { get; set; }

    public Func<string, Task>? BeforeMulticast { get; set; }

    public IReadOnlyList<Multicast> Multicasts
    {
        get
        {
            lock (_gate)
            {
                return [.. _multicasts];
            }
        }
    }

    public Task BroadcastAsync<TState, TSender>(TState state, TSender sender, CancellationToken ct)
        where TSender : struct, IConnectionSender<TState>
        => throw new NotSupportedException();

    public Task MulticastAsync<TState, TSender>(
        IConnectionGroupRegistry groups,
        string groupName,
        TState state,
        TSender sender,
        CancellationToken ct)
        where TSender : struct, IConnectionSender<TState>
        => this.RecordAsync(groups, groupName, state, null);

    public Task MulticastExceptAsync<TState, TSender>(
        IConnectionGroupRegistry groups,
        string groupName,
        IConnection excluded,
        TState state,
        TSender sender,
        CancellationToken ct)
        where TSender : struct, IConnectionSender<TState>
        => this.RecordAsync(groups, groupName, state, excluded);

    public Task BroadcastAsync(ReadOnlyMemory<byte> data, CancellationToken ct) => throw new NotSupportedException();

    public Task MulticastAsync(IConnectionGroupRegistry groups, string groupName, ReadOnlyMemory<byte> data, CancellationToken ct)
        => throw new NotSupportedException();

    public Task MulticastExceptAsync(IConnectionGroupRegistry groups, string groupName, IConnection excluded, ReadOnlyMemory<byte> data, CancellationToken ct)
        => throw new NotSupportedException();

    public Task BroadcastWhereAsync(ReadOnlyMemory<byte> data, Func<IConnection, bool> predicate, CancellationToken ct)
        => throw new NotSupportedException();

    private async Task RecordAsync<TState>(IConnectionGroupRegistry groups, string groupName, TState state, IConnection? excluded)
    {
        if (this.ThrowOnMulticast)
        {
            throw new InvalidOperationException("broadcaster failure");
        }

        Func<string, Task>? gate = this.BeforeMulticast;
        if (gate is not null)
        {
            await gate(groupName).ConfigureAwait(false);
        }

        object boxed = state!;
        FieldInfo field = boxed.GetType().GetField("RawLease", BindingFlags.Public | BindingFlags.Instance)!;
        IBufferLease lease = (IBufferLease)field.GetValue(boxed)!;
        byte[] bytes = lease.Span.ToArray();
        ushort opCode = RealtimeTestKit.ReadOpCode(bytes);
        lock (_gate)
        {
            _multicasts.Add(new Multicast(groupName, opCode, bytes, excluded is not null));
        }

        foreach (IConnection member in groups.GetGroupMembers(groupName))
        {
            if (excluded is not null && ReferenceEquals(member, excluded))
            {
                continue;
            }

            if (_kit.TryGet(member.ConnectionId, out TestConnection? target))
            {
                _kit.Deliver(target!, new SentPacket(opCode, bytes));
            }
        }
    }
}

/// <summary>Group registry that records adds/removes and delegates to the real in-memory store.</summary>
internal sealed class RecordingGroupRegistry : IConnectionGroupRegistry
{
    private readonly InMemoryGroupStore _inner = new();
    private readonly Action<string> _log;
    private readonly Lock _gate = new();
    private readonly List<(string Operation, string Group, ulong ConnectionId)> _operations = [];

    public RecordingGroupRegistry(Action<string> log) => _log = log;

    public IReadOnlyList<(string Operation, string Group, ulong ConnectionId)> Operations
    {
        get
        {
            lock (_gate)
            {
                return [.. _operations];
            }
        }
    }

    /// <summary>Gets the group names the connection was added to (excluding Nalix user-mapping groups), in order.</summary>
    public IReadOnlyList<string> AddedGroups(ulong connectionId)
        => [.. this.Operations
            .Where(o => o.Operation == "add" && o.ConnectionId == connectionId && !o.Group.StartsWith("__user_:", StringComparison.Ordinal))
            .Select(o => o.Group)];

    /// <summary>Gets or sets what runs before an add takes effect.</summary>
    public Func<string, Task>? BeforeAdd { get; set; }

    /// <summary>Gets or sets what runs after an add took effect.</summary>
    public Action<string>? AfterAdd { get; set; }

    public async Task AddToGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
    {
        if (this.BeforeAdd is { } before)
        {
            await before(groupName).ConfigureAwait(false);
        }

        this.Note("add", groupName, connection);
        await _inner.AddToGroupAsync(groupName, connection, cancellationToken).ConfigureAwait(false);
        this.AfterAdd?.Invoke(groupName);
    }

    public Task RemoveFromGroupAsync(string groupName, IConnection connection, CancellationToken cancellationToken = default)
    {
        this.Note("remove", groupName, connection);
        return _inner.RemoveFromGroupAsync(groupName, connection, cancellationToken);
    }

    public Task RemoveFromAllGroupsAsync(IConnection connection, CancellationToken cancellationToken = default)
        => _inner.RemoveFromAllGroupsAsync(connection, cancellationToken);

    public IReadOnlyCollection<IConnection> GetGroupMembers(string groupName) => _inner.GetGroupMembers(groupName);

    private void Note(string operation, string group, IConnection connection)
    {
        lock (_gate)
        {
            _operations.Add((operation, group, connection.ConnectionId));
        }

        if (!group.StartsWith("__user_:", StringComparison.Ordinal))
        {
            _log(operation + ":" + connection.ConnectionId + ":" + group);
        }
    }
}

/// <summary>Builds a real <see cref="ConnectionRegistry"/> over recording connection doubles. Ids and opcodes only.</summary>
internal sealed class RealtimeTestKit
{
    private readonly ConcurrentDictionary<ulong, TestConnection> _connections = new();
    private readonly Lock _logGate = new();
    private readonly List<string> _log = [];
    private long _nextId;

    public RealtimeTestKit(AuthenticationJournal? journal = null)
    {
        this.Hub = Substitute.For<IConnectionHub>();
        _ = this.Hub.GetConnection(Arg.Any<ulong>()).Returns(ci => this.Lookup(ci.Arg<ulong>()));
        this.Registry = new ConnectionRegistry(this.Hub, journal: journal);
        this.Groups = new RecordingGroupRegistry(this.Append);
        this.Broadcaster = new RecordingBroadcaster(this);
    }

    public IConnectionHub Hub { get; }

    public ConnectionRegistry Registry { get; }

    public RecordingGroupRegistry Groups { get; }

    public RecordingBroadcaster Broadcaster { get; }

    /// <summary>Gets a publisher over the recording doubles.</summary>
    public RealtimePublisher Publisher => new(this.Hub, this.Broadcaster, this.Groups, this.Registry);

    /// <summary>Gets the ordered log of "send:&lt;connection&gt;:&lt;opcode&gt;" and "disconnect:&lt;connection&gt;:&lt;reason&gt;" events.</summary>
    public IReadOnlyList<string> Log
    {
        get
        {
            lock (_logGate)
            {
                return [.. _log];
            }
        }
    }

    public static ushort ReadOpCode(ReadOnlySpan<byte> frame) => (ushort)(frame[0] | (frame[1] << 8));

    public static EffectivePermissionSet Permissions(OrganizationId organizationId, params string[] permissions)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = organizationId,
                Id = RoleId.NewVersion7(),
                Slug = "test",
                DisplayName = "Test",
                Priority = 10,
                AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                IsSystem = false,
                Permissions = [.. permissions],
                Inherits = [],
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
        ]);

    /// <summary>Creates a connection, registers it and binds an authenticated principal for the given member.</summary>
    public TestConnection Connect(OrganizationId organizationId, MemberId memberId, params string[] permissions)
        => this.ConnectDevice(organizationId, memberId, DeviceSessionId.NewVersion7(), permissions);

    /// <summary>Creates a connection bound to a specific device session.</summary>
    public TestConnection ConnectDevice(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId deviceSessionId,
        params string[] permissions)
    {
        ulong id = (ulong)Interlocked.Increment(ref _nextId);
        IConnection connection = Substitute.For<IConnection>();
        _ = connection.ConnectionId.Returns(id);
        _ = connection.IsDisposed.Returns(false);

        IConnection.ITransport transport = Substitute.For<IConnection.ITransport, IDatagramTransport>();
        _ = transport.AcquireSendLockAsync(default)
            .ReturnsForAnyArgs(new ValueTask<IAsyncDisposable>(Substitute.For<IAsyncDisposable>()));
        _ = connection.Transport.Returns(transport);

        TestConnection test = new(connection, id, organizationId, memberId);
        _connections[id] = test;

        transport.When(t => t.SendAsyncCore(Arg.Any<IBufferLease>(), Arg.Any<CancellationToken>()))
            .Do(ci =>
            {
                if (test.SendError is { } error)
                {
                    throw error;
                }

                if (test.ThrowOnSend)
                {
                    throw new IOException("send failed");
                }

                byte[] bytes = ci.Arg<IBufferLease>().Span.ToArray();
                this.Deliver(test, new SentPacket(ReadOpCode(bytes), bytes));
            });
        _ = transport.SendAsyncCore(Arg.Any<IBufferLease>(), Arg.Any<CancellationToken>())
            .Returns(_ => new ValueTask(test.SendGate ?? Task.CompletedTask));
        connection.When(c => c.Disconnect(Arg.Any<string>()))
            .Do(ci =>
            {
                string reason = ci.Arg<string>();
                test.RecordDisconnect(reason);
                this.Append("disconnect:" + id + ":" + reason);
            });

        _ = this.Registry.TryMarkNegotiated(connection);
        this.Registry.BindPrincipal(connection, new AuthenticatedPrincipal(
            organizationId,
            memberId,
            deviceSessionId,
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            Permissions(organizationId, permissions),
            0));
        return test;
    }

    internal bool TryGet(ulong id, out TestConnection? connection) => _connections.TryGetValue(id, out connection);

    internal void Deliver(TestConnection target, SentPacket packet)
    {
        target.Record(packet);
        this.Append("send:" + target.Id + ":" + packet.OpCode.ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
    }

    internal void Append(string entry)
    {
        lock (_logGate)
        {
            _log.Add(entry);
        }
    }

    private IConnection? Lookup(ulong id) => _connections.TryGetValue(id, out TestConnection? c) ? c.Connection : null;
}
