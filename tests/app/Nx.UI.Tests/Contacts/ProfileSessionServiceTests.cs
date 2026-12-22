// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Storage;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Direct tests of <see cref="ProfileSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and the in-memory sidecar handler hold no unmanaged resources; the transfer service is disposed by the test.")]
public sealed class ProfileSessionServiceTests
{
    private static Task<(OpStatus Status, MemberProfileModel? Profile)> Update(ProfileSessionService service, string name, Guid avatar = default)
        => service.UpdateOwnProfileAsync(name, "", MemberGender.Unspecified, 1, 1, 2000, "", avatar, Guid.Empty);

    private static void ArrangeUpdate(ISocketSession socket, OpStatus status, MemberProfileSnapshot? snapshot)
        => _ = socket.Members.UpdateOwnProfileAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MemberGender>(), Arg.Any<byte>(), Arg.Any<byte>(),
                Arg.Any<short>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((status, snapshot));

    [Fact]
    public async Task UpdateOwnProfile_Success_WritesDisplayNameToState()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        FakeWorkspaceSessionState state = new();
        ProfileSessionService service = new(socket.Members, transfer, state);
        ArrangeUpdate(socket, OpStatus.Ok, ContactAndManagementBehaviourTests.Snapshot("Tên mới"));

        (OpStatus status, MemberProfileModel? profile) = await Update(service, "Tên mới").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotNull(profile);
        Assert.Equal("Tên mới", state.Account.DisplayName);
    }

    [Fact]
    public async Task UpdateOwnProfile_Failure_LeavesStateAccountUntouched()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        FakeWorkspaceSessionState state = new();
        ServerAccountDescriptor before = state.Account;
        ProfileSessionService service = new(socket.Members, transfer, state);
        ArrangeUpdate(socket, OpStatus.Forbidden, null);

        (OpStatus status, MemberProfileModel? profile) = await Update(service, "Khác").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null(profile);
        Assert.Same(before, state.Account);
    }

    [Fact]
    public async Task UpdateOwnProfile_WritesAccountBeforeDownloadingMedia()
    {
        Guid avatar = Guid.CreateVersion7();
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        FakeWorkspaceSessionState state = new();
        ProfileSessionService service = new(socket.Members, transfer, state);
        string? nameWhenDownloadStarted = null;
        MemberProfileSnapshot snapshot = ContactAndManagementBehaviourTests.Snapshot("Tên mới") with { AvatarObjectId = avatar };
        ArrangeUpdate(socket, OpStatus.Ok, snapshot);
        _ = socket.Storage.RequestObjectDownloadAsync(avatar, Arg.Any<CancellationToken>()).Returns(ci =>
        {
            nameWhenDownloadStarted = state.Account.DisplayName;
            return new ObjectDownloadTicketOutcome(OpStatus.Fault, avatar, string.Empty, string.Empty, string.Empty, string.Empty, 0, 0);
        });

        (OpStatus status, _) = await Update(service, "Tên mới", avatar).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal("Tên mới", nameWhenDownloadStarted);
    }

    [Fact]
    public async Task GetMemberProfile_NullTarget_SendsEmptyGuid()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        ProfileSessionService service = new(socket.Members, transfer, new FakeWorkspaceSessionState());
        _ = socket.Members.GetMemberProfileAsync(Guid.Empty, Arg.Any<CancellationToken>()).Returns((OpStatus.NotFound, null));

        _ = await service.GetMemberProfileAsync().ConfigureAwait(true);

        _ = await socket.Members.Received(1).GetMemberProfileAsync(Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetMemberProfile_NotOk_ReturnsStatusAndNullProfile()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        ProfileSessionService service = new(socket.Members, transfer, new FakeWorkspaceSessionState());
        _ = socket.Members.GetMemberProfileAsync(SessionHarness.Other, Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, null));

        (OpStatus status, MemberProfileModel? profile) = await service.GetMemberProfileAsync(SessionHarness.Other).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null(profile);
    }
}
