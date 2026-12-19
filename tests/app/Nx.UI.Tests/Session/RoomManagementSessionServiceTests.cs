// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Storage;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Direct tests of <see cref="RoomManagementSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and the in-memory sidecar handler hold no unmanaged resources; the transfer service is disposed by the test.")]
public sealed class RoomManagementSessionServiceTests
{
    private static readonly Guid s_room = SessionHarness.Room;

    private static RoomManagementSessionService Create(ISocketSession socket, HttpClient http, out WorkspaceObjectTransferService transfer)
    {
        transfer = new WorkspaceObjectTransferService(socket, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        return new RoomManagementSessionService(socket, transfer, new LocalizationService(), TimeProvider.System, new FakeWorkspaceSessionState());
    }

    private static void ArrangeUpload(ISocketSession socket, Guid objectId)
    {
        _ = socket.RequestObjectUploadAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket", 0));
        _ = socket.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
    }

    private static void ArrangeSend(ISocketSession socket, Guid clientId)
        => _ = socket.SendMessageAsync(
                s_room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, s_room, clientId, Guid.CreateVersion7(), 7, 1_700_000_000_000));

    public static TheoryData<string> PassThroughCases() => RoomManagementPassThroughCases.All();

    [Theory]
    [MemberData(nameof(PassThroughCases))]
    public void PassThroughs_CallTheSocketOnceWithTheSameArguments(string name)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            Task<OpStatus> expected = Task.FromResult(OpStatus.Forbidden);

            Task<OpStatus> actual = RoomManagementPassThroughCases.InvokeAndVerify(name, service, socket, expected);

            Assert.Same(expected, actual);
        }
    }

    [Fact]
    public void AddRoomMembers_NullIds_ThrowsSynchronously()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            _ = Assert.Throws<ArgumentNullException>(() =>
            {
                _ = service.AddRoomMembersAsync(s_room, null!);
            });
        }
    }

    [Fact]
    public async Task AddRoomMembers_EmptyIds_SendsEmptyArray()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            _ = socket.AddRoomMembersAsync(s_room, Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            _ = await service.AddRoomMembersAsync(s_room, []).ConfigureAwait(true);

            _ = await socket.Received(1).AddRoomMembersAsync(s_room, Arg.Is<Guid[]>(a => a.Length == 0), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SearchRoomMessages_NullFilters_SendLimit50AndZeroBounds()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            _ = socket.SearchRoomMessagesAsync(
                    Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)[]));

            _ = await service.SearchRoomMessagesAsync(s_room, "xin").ConfigureAwait(true);

            _ = await socket.Received(1).SearchRoomMessagesAsync(s_room, "xin", Guid.Empty, 0L, 0L, 30, 0L, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SearchRoomMessages_NotOk_ReturnsEmpty()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            ChatMessageSnapshot one = new(Guid.CreateVersion7(), s_room, 1, 1, SessionHarness.Other, Guid.Empty, MessageKind.User, Guid.Empty, "x", [], false, 1, 0, false);
            _ = socket.SearchRoomMessagesAsync(
                    Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Forbidden, (IReadOnlyList<ChatMessageSnapshot>)[one]));

            Assert.Empty(await service.SearchRoomMessagesAsync(s_room, "xin").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task LoadMutualGroups_EmptyOrFailed_ReturnsEmpty()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            _ = socket.ListMutualGroupsAsync(SessionHarness.Other, Arg.Any<CancellationToken>()).Returns(
                (OpStatus.Ok, (IReadOnlyList<MutualGroupSnapshot>)[]),
                (OpStatus.Fault, (IReadOnlyList<MutualGroupSnapshot>)[]));

            Assert.Empty(await service.LoadMutualGroupsAsync(SessionHarness.Other).ConfigureAwait(true));
            Assert.Empty(await service.LoadMutualGroupsAsync(SessionHarness.Other).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task LoadMutualGroups_Ok_MapsNameKindAndMemberCount()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            Guid roomId = Guid.NewGuid();
            IReadOnlyList<MutualGroupSnapshot> groups = [new MutualGroupSnapshot(roomId, RoomKind.PrivateChannel, "Team", Guid.Empty, 3)];
            _ = socket.ListMutualGroupsAsync(SessionHarness.Other, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, groups));

            IReadOnlyList<ConversationRoomItem> items = await service.LoadMutualGroupsAsync(SessionHarness.Other).ConfigureAwait(true);

            ConversationRoomItem item = Assert.Single(items);
            Assert.Equal(roomId, item.RoomId);
            Assert.Equal("Team", item.Title);
            Assert.Equal(ConversationKind.PrivateChannel, item.Kind);
            Assert.Equal(3, item.MemberCount);
        }
    }

    [Fact]
    public async Task LoadRoomBoardItems_NotOk_ReturnsEmpty()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            RoomBoardItemSnapshot item = new(Guid.CreateVersion7(), s_room, SessionHarness.Me, "A", RoomBoardItemKind.Note, "t", "c", 0, false, 1);
            _ = socket.ListRoomBoardItemsAsync(s_room, Arg.Any<CancellationToken>())
                .Returns((OpStatus.Forbidden, (IReadOnlyList<RoomBoardItemSnapshot>)[item]));

            Assert.Empty(await service.LoadRoomBoardItemsAsync(s_room).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task UpsertRoomBoardItem_NullDue_SendsZero()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            Guid item = Guid.CreateVersion7();
            _ = socket.UpsertRoomBoardItemAsync(
                    Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<RoomBoardItemKind>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Forbidden, null));

            _ = await service.UpsertRoomBoardItemAsync(item, s_room, RoomBoardItemKind.Note, "t", "c", null, true).ConfigureAwait(true);

            _ = await socket.Received(1).UpsertRoomBoardItemAsync(item, s_room, RoomBoardItemKind.Note, "t", "c", 0L, true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendAttachmentMessage_UploadFails_ThrowsInvalidOperationException()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            _ = socket.RequestObjectUploadAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Fault, Guid.Empty, string.Empty, string.Empty, 0));

            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SendAttachmentMessageAsync(
                s_room, Guid.CreateVersion7(), ContactAndManagementBehaviourTests.File("a.txt", "text/plain"), "cap", null)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendAttachmentMessage_Success_SendsAttachmentObjectId()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            ArrangeUpload(socket, objectId);
            ArrangeSend(socket, clientId);

            ChatMessageItem sent = await service
                .SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.txt", "text/plain"), " cap ", null)
                .ConfigureAwait(true);

            Assert.Equal(objectId, sent.Attachment!.ObjectId);
            Assert.Equal("cap", sent.Body);
            _ = await socket.Received(1).SendMessageAsync(s_room, clientId, "cap", null, null, false, objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendAttachmentMessage_NonImage_PassesNullPreviewBytes()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        RoomManagementSessionService service = Create(socket, http, out WorkspaceObjectTransferService transfer);
        using (transfer)
        {
            ArrangeUpload(socket, objectId);
            ArrangeSend(socket, clientId);

            ChatMessageItem document = await service
                .SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.pdf", "application/pdf"), string.Empty, null)
                .ConfigureAwait(true);
            ChatMessageItem image = await service
                .SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.png", "image/png"), string.Empty, null)
                .ConfigureAwait(true);

            Assert.Null(document.Attachment!.ImageBytes);
            Assert.Equal("a.pdf", document.Body);
            Assert.NotNull(image.Attachment!.ImageBytes);
        }
    }
}
