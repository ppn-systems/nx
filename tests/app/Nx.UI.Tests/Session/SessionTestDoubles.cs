// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Shell.Services;
using Nx.Shell.Services.Abstractions;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Counts <see cref="Post"/> calls so tests can prove no code captured a synchronization context.</summary>
internal sealed class CountingSynchronizationContext : SynchronizationContext
{
    private int _posts;

    public int PostCount => Volatile.Read(ref _posts);

    public override void Post(SendOrPostCallback d, object? state)
    {
        _ = Interlocked.Increment(ref _posts);
        base.Post(d, state);
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        _ = Interlocked.Increment(ref _posts);
        base.Send(d, state);
    }
}

/// <summary>Mutable stand-in for the session state the collaborators read live.</summary>
internal sealed class FakeWorkspaceSessionState : IWorkspaceSessionState
{
    public ServerAccountDescriptor Account { get; set; } = SessionHarness.NewAccount();

    public OmnichannelPermissionSet OmnichannelPermissions { get; set; } = OmnichannelPermissionSet.Empty;

    public bool IsDisposed { get; set; }
}

/// <summary>Answers the sidecar presign and PUT calls so attachment uploads succeed without a network.</summary>
internal sealed class FakeSidecarHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = request.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"url\":\"https://s3.example.test/object\",\"method\":\"PUT\",\"expiresAtUnixMs\":1}",
                    Encoding.UTF8,
                    "application/json"),
            }
            : new HttpResponseMessage(HttpStatusCode.OK);
        return Task.FromResult(response);
    }
}

/// <summary>
/// Builds a <see cref="SocketWorkspaceSession"/> over a substituted <see cref="ISocketSession"/> and records the
/// order of every subscribe, subscription dispose and socket dispose in <see cref="Log"/>.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
internal sealed class SessionHarness : IAsyncDisposable
{
    public static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-00000000f100");
    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    public static readonly Guid Other = Guid.Parse("01930000-0000-7000-8000-00000000f301");

    public static readonly string[] SubscribeOrder =
    [
        "SubscribeRoomTimeline",
        "SubscribeRoomListChanges",
        "SubscribeConversationLabelsChanged",
        "SubscribeContactsChanged",
        "SubscribeChannelMessages",
        "SubscribeConversationChanges",
        "SubscribeChannelAccountStatusChanges",
        "SubscribeTagsChanged",
        "SubscribeQuickRepliesChanged",
        "SubscribeChannelContactChanged",
        "SubscribeMemberPermissionsChanged",
    ];

    private readonly Lock _logLock = new();
    private readonly List<string> _log = [];
    private Action<ContactsChangedPush>? _contacts;
    private Action<QuickReplyScope>? _quickReplies;

    public SessionHarness(string[] permissions, HttpClient? http = null)
    {
        this.Socket = Substitute.For<ISocketSession>();
        _ = this.Socket.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>())
            .Returns(_ => this.Subscribed("SubscribeRoomTimeline"));
        _ = this.Socket.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>())
            .Returns(_ => this.Subscribed("SubscribeRoomListChanges"));
        _ = this.Socket.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>())
            .Returns(_ => this.Subscribed("SubscribeConversationLabelsChanged"));
        _ = this.Socket.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>())
            .Returns(ci =>
            {
                _contacts = ci.Arg<Action<ContactsChangedPush>>();
                return this.Subscribed("SubscribeContactsChanged");
            });
        _ = this.Socket.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>())
            .Returns(_ => this.Subscribed("SubscribeChannelMessages"));
        _ = this.Socket.SubscribeConversationChanges(Arg.Any<Action<ConversationSnapshot>>())
            .Returns(_ => this.Subscribed("SubscribeConversationChanges"));
        _ = this.Socket.SubscribeChannelAccountStatusChanges(Arg.Any<Action<ChannelAccountSnapshot>>())
            .Returns(_ => this.Subscribed("SubscribeChannelAccountStatusChanges"));
        _ = this.Socket.SubscribeTagsChanged(Arg.Any<Action<IReadOnlyList<TagSnapshot>>>())
            .Returns(_ => this.Subscribed("SubscribeTagsChanged"));
        _ = this.Socket.SubscribeQuickRepliesChanged(Arg.Any<Action<QuickReplyScope>>())
            .Returns(ci =>
            {
                _quickReplies = ci.Arg<Action<QuickReplyScope>>();
                return this.Subscribed("SubscribeQuickRepliesChanged");
            });
        _ = this.Socket.SubscribeChannelContactChanged(Arg.Any<Action<ChannelContactSnapshot>>())
            .Returns(_ => this.Subscribed("SubscribeChannelContactChanged"));
        _ = this.Socket.SubscribeMemberPermissionsChanged(Arg.Any<Action<string[]>>())
            .Returns(_ => this.Subscribed("SubscribeMemberPermissionsChanged"));
#pragma warning disable CA2012 // NSubstitute configuration call, the ValueTask is never consumed.
        _ = this.Socket.DisposeAsync().Returns(_ =>
        {
            this.Append("SocketDispose");
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012

        this.Session = new SocketWorkspaceSession(
            NewAccount(permissions),
            this.Socket,
            localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef"),
            storageClient: http is null ? null : new SidecarStorageHttpClient(RandomScope(), http));
    }

    public ISocketSession Socket { get; }

    public SocketWorkspaceSession Session { get; }

    public IReadOnlyList<string> Log
    {
        get
        {
            lock (_logLock)
            {
                return [.. _log];
            }
        }
    }

    public static ServerAccountDescriptor NewAccount(params string[] permissions)
        => new()
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Org",
            OrganizationSlug = "org",
            MemberId = Me,
            DisplayName = "Tôi",
            EffectivePermissions = new HashSet<string>(permissions),
        };

    public static string RandomScope() => Guid.NewGuid().ToString("N")[..16];

    public void PushContacts() => _contacts!(new ContactsChangedPush(ContactsChangeKind.SnapshotChanged, Guid.Empty));

    public void PushQuickReplies(QuickReplyScope scope) => _quickReplies!(scope);

    public ValueTask DisposeAsync() => this.Session.DisposeAsync();

    private IDisposable Subscribed(string name)
    {
        this.Append(name);
        IDisposable subscription = Substitute.For<IDisposable>();
        subscription.When(s => s.Dispose()).Do(_ => this.Append("Dispose:" + name));
        return subscription;
    }

    private void Append(string entry)
    {
        lock (_logLock)
        {
            _log.Add(entry);
        }
    }
}

/// <summary>One shared body for the ten room-management pass-through methods (facade and collaborator tests).</summary>
internal static class RoomManagementPassThroughCases
{
    public static readonly string[] Names =
    [
        "RemoveRoomMemberAsync",
        "SetRoomMemberRoleAsync",
        "UpdateRoomProfileAsync",
        "UpdateRoomManagementAsync",
        "LeaveRoomAsync",
        "DeleteRoomAsync",
        "SetRoomPreferenceAsync",
        "ClearRoomHistoryAsync",
        "SetMessagePinnedAsync",
        "DeleteRoomBoardItemAsync",
    ];

    public static TheoryData<string> All() => [.. Names];

    /// <summary>Arranges the matching socket call to return <paramref name="expected"/>, invokes the target, verifies one call with the same arguments.</summary>
    public static Task<OpStatus> InvokeAndVerify(
        string name,
        IRoomManagementWorkspaceSession target,
        ISocketSession socket,
        Task<OpStatus> expected)
    {
        Guid room = SessionHarness.Room;
        Guid other = SessionHarness.Other;
        using CancellationTokenSource cts = new();
        CancellationToken ct = cts.Token;
        Task<OpStatus> actual;
        switch (name)
        {
            case "RemoveRoomMemberAsync":
                _ = socket.RemoveRoomMemberAsync(room, other, ct).Returns(expected);
                actual = target.RemoveRoomMemberAsync(room, other, ct);
                _ = socket.Received(1).RemoveRoomMemberAsync(room, other, ct);
                break;
            case "SetRoomMemberRoleAsync":
                _ = socket.SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct).Returns(expected);
                actual = target.SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct);
                _ = socket.Received(1).SetRoomMemberRoleAsync(room, other, RoomMemberRole.Moderator, ct);
                break;
            case "UpdateRoomProfileAsync":
                _ = socket.UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct).Returns(expected);
                actual = target.UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct);
                _ = socket.Received(1).UpdateRoomProfileAsync(room, "Tên", "Chủ đề", other, ct);
                break;
            case "UpdateRoomManagementAsync":
                _ = socket.UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct).Returns(expected);
                actual = target.UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct);
                _ = socket.Received(1).UpdateRoomManagementAsync(room, RoomMemberPermissions.SendMessages, true, false, 3600, ct);
                break;
            case "LeaveRoomAsync":
                _ = socket.LeaveRoomAsync(room, ct).Returns(expected);
                actual = target.LeaveRoomAsync(room, ct);
                _ = socket.Received(1).LeaveRoomAsync(room, ct);
                break;
            case "DeleteRoomAsync":
                _ = socket.DeleteRoomAsync(room, ct).Returns(expected);
                actual = target.DeleteRoomAsync(room, ct);
                _ = socket.Received(1).DeleteRoomAsync(room, ct);
                break;
            case "SetRoomPreferenceAsync":
                _ = socket.SetRoomPreferenceAsync(room, true, 99L, true, ct).Returns(expected);
                actual = target.SetRoomPreferenceAsync(room, true, 99L, true, ct);
                _ = socket.Received(1).SetRoomPreferenceAsync(room, true, 99L, true, ct);
                break;
            case "ClearRoomHistoryAsync":
                _ = socket.ClearRoomHistoryAsync(room, 42L, ct).Returns(expected);
                actual = target.ClearRoomHistoryAsync(room, 42L, ct);
                _ = socket.Received(1).ClearRoomHistoryAsync(room, 42L, ct);
                break;
            case "SetMessagePinnedAsync":
                _ = socket.SetMessagePinnedAsync(room, other, true, ct).Returns(expected);
                actual = target.SetMessagePinnedAsync(room, other, true, ct);
                _ = socket.Received(1).SetMessagePinnedAsync(room, other, true, ct);
                break;
            case "DeleteRoomBoardItemAsync":
                _ = socket.DeleteRoomBoardItemAsync(room, other, ct).Returns(expected);
                actual = target.DeleteRoomBoardItemAsync(room, other, ct);
                _ = socket.Received(1).DeleteRoomBoardItemAsync(room, other, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown pass-through case.");
        }

        return actual;
    }
}
