// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Chat.Messages;
using Nx.Application.Chat.Rooms;
using Nx.Application.Identity.Organizations;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Identity.Organizations;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>
/// Counts, with <c>pg_stat_statements</c>, the transactions and statements of the chat read paths, and checks that the single
/// guard read answers like the separate reads it replaces.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChatReadPathCostIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync(withStatements: true).ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task ReadPaths_TransactionAndStatementCounts()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("cost", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);

        RequestContext context = _db.Context(organization, members[1]);
        RoomSyncService sync = new(_db.RoomAccess, _db.Timeline, _db.Identity.Members, new NullGroups(), _db.Time, _db.Rooms);
        RoomPresenceService presence = new(_db.Rooms, _db.RoomAccess, new NullPresence());
        RoomMessagingService messaging = _db.CreateMessaging();
        ConnectionRoomBinder binder = new(_db.Rooms, new NullGroups());

        // Each pin is one tenant transaction.
        (int Transactions, int Statements) typing = await this.CountAsync(async () =>
            Assert.Equal(OpStatus.Ok, await presence.SetTypingAsync(context, room, true, null).ConfigureAwait(false))).ConfigureAwait(true);
        Assert.Equal((1, 1), typing);

        // Guard, then the delta page with its mention, reaction and poll hydration.
        (int Transactions, int Statements) delta = await this.CountAsync(async () =>
            Assert.Equal(OpStatus.Ok, (await sync.SyncRoomAsync(context, room, 0, 50).ConfigureAwait(false)).Status)).ConfigureAwait(true);
        Assert.Equal((2, 5), delta);

        (int Transactions, int Statements) history = await this.CountAsync(async () =>
            Assert.Equal(OpStatus.Ok, (await sync.GetRoomHistoryAsync(context, room, 0, 50).ConfigureAwait(false)).Status)).ConfigureAwait(true);
        Assert.Equal((2, 5), history);

        // Guard, then the member-row lock and the cursor update, which share one round trip (ChatReadPathRoundTripIntegrationTests).
        // The count needs a snapshot taken after the lock wait, so the two cannot be one statement.
        (int Transactions, int Statements) read = await this.CountAsync(async () =>
            Assert.Equal(OpStatus.Ok, await messaging.MarkRoomReadAsync(context, room, 1).ConfigureAwait(false))).ConfigureAwait(true);
        Assert.Equal((2, 3), read);

        (int Transactions, int Statements) bind = await this.CountAsync(
            () => binder.BindConnectionRoomsAsync(context, CancellationToken.None)).ConfigureAwait(true);
        Assert.Equal((1, 1), bind);
    }

    [Fact]
    public async Task GuardRead_AnswersLikeTheSeparateReads()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("gdA", 3).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> others) = await _db.SeedOrganizationAsync("gdB", 1).ConfigureAwait(true);
        MemberId owner = members[0];
        MemberId outsider = members[2];
        MemberId disabled = await _db.AddMemberAsync(organization, MemberStatus.Disabled).ConfigureAwait(true);
        RoomId privateRoom = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, disabled]).ConfigureAwait(true);
        RoomId publicRoom = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner]).ConfigureAwait(true);
        RoomId foreignRoom = await _db.CreateChannelAsync(other, RoomKind.PublicChannel, others[0], [others[0]]).ConfigureAwait(true);

        RoomAccessCheck ok = await this.GuardAsync(organization, owner, privateRoom).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok.Status);
        Assert.Equal(owner, ok.Caller!.Id);
        Assert.StartsWith("Member ", ok.Caller.DisplayName, StringComparison.Ordinal);
        Assert.Equal(privateRoom, ok.Room!.Id);
        Assert.Equal(2, ok.Room.MemberCount);
        Assert.Equal(RoomMemberRole.Owner, ok.Membership!.Role);
        Assert.True(ok.ChatReceiptsEnabled);

        Assert.Equal(OpStatus.NotFound, (await this.GuardAsync(organization, outsider, privateRoom).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await this.GuardAsync(organization, outsider, publicRoom).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.GuardAsync(organization, owner, RoomId.NewVersion7()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.GuardAsync(organization, owner, foreignRoom).ConfigureAwait(true)).Status);

        foreach (MemberId refused in new[] { disabled, others[0] })
        {
            RoomAccessCheck check = await this.GuardAsync(organization, refused, privateRoom).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, check.Status);
            Assert.Null(check.Room);
            Assert.Null(check.Membership);
        }

        IReadOnlyList<RoomId> ownerRooms = await _db.Rooms.ListActiveMemberRoomIdsAsync(organization, owner).ConfigureAwait(true);
        Assert.Equal(new[] { privateRoom, publicRoom }.OrderBy(static r => r.Value), ownerRooms.OrderBy(static r => r.Value));
        Assert.Empty(await _db.Rooms.ListActiveMemberRoomIdsAsync(organization, disabled).ConfigureAwait(true));
        Assert.Empty(await _db.Rooms.ListActiveMemberRoomIdsAsync(other, owner).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReceiptsSetting_ChangedByAnAdmin_AppliesOnTheNextRead()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("rcpt", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        RequestContext context = _db.Context(organization, members[1]);
        RequestContext admin = OrganizationUnitHarness.ContextWithPermissions(organization, members[0], Permissions.OrganizationSettingsManage);
        OrganizationSettingsService settings = new(
            _db.Identity.Organizations, Substitute.For<IOrganizationRealtimeNotifier>(), _db.Time, _db.Identity.Sessions, Substitute.For<IOpenSessionConnections>());
        RecordingPresence notifier = new();
        RoomPresenceService presence = new(_db.Rooms, _db.RoomAccess, notifier);
        RoomMessagingService messaging = new(
            _db.RoomAccess, _db.Timeline, new SendPathHarness.NoopNotifier(), _db.Time, NullLogger.Instance, new InMemoryStorageObjectStore(), _db.Precheck, notifier);

        foreach (bool enabled in new[] { true, false, true })
        {
            Assert.Equal(OpStatus.Ok, await settings.SetChatReceiptsEnabledAsync(admin, enabled).ConfigureAwait(true));
            long seq = (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true)).Message!.RoomSeq;
            notifier.Reset();

            Assert.Equal(OpStatus.Ok, await presence.SetTypingAsync(context, room, true, null).ConfigureAwait(true));
            (OpStatus status, RoomReadStates states) = await presence.GetRoomReadStatesAsync(context, room).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await messaging.MarkRoomReadAsync(context, room, seq).ConfigureAwait(true));

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(enabled, states.ReceiptsEnabled);
            Assert.Equal(enabled ? 2 : 0, states.ReadSeqs.Count);
            Assert.Equal(enabled ? 1 : 0, notifier.Typings);
            Assert.Equal(enabled ? 1 : 0, notifier.Receipts);
        }
    }

    private Task<RoomAccessCheck> GuardAsync(OrganizationId organization, MemberId member, RoomId room)
        => CallerRoomAccessGuard.RequireRoomMemberAsync(_db.RoomAccess, _db.Context(organization, member), room);

    private async Task<(int Transactions, int Statements)> CountAsync(Func<Task> action)
    {
        _ = await _db.AdminScalarAsync<string>("SELECT 'x' FROM pg_stat_statements_reset() LIMIT 1").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        List<object?[]> rows = await _db.AdminRowsAsync(
            """
            SELECT query, calls
            FROM pg_stat_statements
            WHERE userid = (SELECT usesysid FROM pg_user WHERE usename = 'nx_runtime')
              AND dbid = (SELECT oid FROM pg_database WHERE datname = current_database());
            """).ConfigureAwait(false);

        int transactions = 0;
        int statements = 0;
        foreach (object?[] row in rows)
        {
            string query = ((string)row[0]!).TrimStart();
            int calls = (int)(long)row[1]!;
            if (query.StartsWith("SELECT set_config", StringComparison.OrdinalIgnoreCase))
            {
                transactions += calls;
            }
            else if (query.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) && !query.StartsWith("SELECT pg_", StringComparison.OrdinalIgnoreCase))
            {
                statements += calls;
            }
            else if (query.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) || query.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            {
                statements += calls;
            }
        }

        return (transactions, statements);
    }

    private sealed class RecordingPresence : IRoomPresenceNotifier
    {
        public int Typings { get; private set; }

        public int Receipts { get; private set; }

        public void Reset() => (this.Typings, this.Receipts) = (0, 0);

        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Typings++;
            return Task.CompletedTask;
        }

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default)
        {
            this.Receipts++;
            return Task.CompletedTask;
        }
    }

    private sealed class NullPresence : IRoomPresenceNotifier
    {
        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullGroups : IConnectionGroupMembership
    {
        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
    }
}
