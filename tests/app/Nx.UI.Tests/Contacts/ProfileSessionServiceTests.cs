// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Storage;
using Nx.UI.Core.Contacts;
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
    public async Task UpdateOwnProfile_WritesAccountBeforeDownloadingMedia()
    {
        Guid avatar = Guid.CreateVersion7();
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        FakeWorkspaceSessionState state = new();
        ProfileSessionService service = new(socket.Members, transfer, state, static read => read);
        string? nameWhenDownloadStarted = null;
        MemberProfileSnapshot snapshot = ContactAndManagementBehaviourTests.Snapshot("Tên mới") with { AvatarObjectId = avatar };
        ArrangeUpdate(socket, OpStatus.Ok, snapshot);
        _ = socket.Storage.RequestObjectDownloadTicketAsync(avatar, Arg.Any<CancellationToken>()).Returns(ci =>
        {
            nameWhenDownloadStarted = state.Account.DisplayName;
            return new ObjectDownloadTicketOutcome(OpStatus.Fault, string.Empty, string.Empty);
        });

        (OpStatus status, _) = await Update(service, "Tên mới", avatar).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal("Tên mới", nameWhenDownloadStarted);
    }

    [Fact]
    public async Task GetMemberProfile_NotOk_ReturnsStatusAndNullProfile()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        ProfileSessionService service = new(socket.Members, transfer, new FakeWorkspaceSessionState(), static read => read);
        _ = socket.Members.GetMemberProfileAsync(SessionHarness.Other, Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, null));

        (OpStatus status, MemberProfileModel? profile) = await service.GetMemberProfileAsync(SessionHarness.Other).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null(profile);
    }

    [Fact]
    public async Task ReadOwnProfile_ReadsTheCallersProfileAndDownloadsNoPicture()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        ProfileSessionService service = new(socket.Members, transfer, new FakeWorkspaceSessionState(), static read => read);
        Guid avatar = Guid.CreateVersion7();
        Guid cover = Guid.CreateVersion7();
        MemberProfileSnapshot snapshot = ContactAndManagementBehaviourTests.Snapshot("Tên") with { AvatarObjectId = avatar, CoverObjectId = cover };
        _ = socket.Members.GetMemberProfileAsync(Guid.Empty, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, snapshot));

        (OpStatus status, MemberProfileModel? profile) = await service.ReadOwnProfileAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal((avatar, cover), (profile!.AvatarObjectId, profile.CoverObjectId));
        Assert.Empty(socket.Storage.ReceivedCalls());
    }
}
