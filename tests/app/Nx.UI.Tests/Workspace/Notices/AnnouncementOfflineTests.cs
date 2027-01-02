// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notices;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the session is disposed via await using.")]
public sealed class AnnouncementOfflineTests
{
    [Fact]
    public async Task ACallWithoutAnAnswer_IsAStatus_NotAnException()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Announcements.ListMyAnnouncementsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<(OpStatus, IReadOnlyList<Nx.Socket.Identity.Organizations.AnnouncementSnapshot>)>(new TimeoutException()));
        _ = socket.Announcements.DismissAnnouncementAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(new InvalidOperationException("not connected")));
        SocketWorkspaceSession session = new(Account(), socket);
        await using (session.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<AnnouncementItem> rows) = await session.Announcements.ListAnnouncementsAsync().ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, status);
            Assert.Empty(rows);
            Assert.Equal(OpStatus.Unavailable, await session.Announcements.DismissAnnouncementAsync(Guid.CreateVersion7()).ConfigureAwait(true));
        }
    }

    private static ServerAccountDescriptor Account()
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
            OrganizationName = "acme",
            OrganizationSlug = "acme",
            MemberId = Guid.Parse("01930000-0000-7000-8000-0000000000b1"),
            DisplayName = "Tôi",
        };
}
