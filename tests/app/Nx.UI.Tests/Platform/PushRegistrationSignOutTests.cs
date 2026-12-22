// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Platform;

[Collection("Headless")]
public sealed class PushRegistrationSignOutTests
{
    [Fact]
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
    public async Task ExplicitSignOut_UnregistersPush_ButDisposeAloneDoesNot()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

        // Explicit sign-out: unregister is called, before the workspace is disposed.
        IWorkspaceSession signedOut = CreateSession("0123456789abcdef");
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(signedOut).ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

#pragma warning disable CA2012 // Recorded by NSubstitute only; never executed.
            Received.InOrder(() =>
            {
                _ = ((IPushRegistrationWorkspaceSession)signedOut).UnregisterPushAsync(Arg.Any<CancellationToken>());
                _ = signedOut.DisposeAsync();
            });
#pragma warning restore CA2012
        }

        // App quit: workspaces are only disposed, the registration is kept.
        IWorkspaceSession quit = CreateSession("fedcba9876543210");
        AppShellViewModel quitShell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
        await quitShell.AttachSessionAsync(quit).ConfigureAwait(true);
        await quitShell.DisposeAsync().ConfigureAwait(true);

        _ = ((IPushRegistrationWorkspaceSession)quit).DidNotReceive().UnregisterPushAsync(Arg.Any<CancellationToken>());
    }

    private static IWorkspaceSession CreateSession(string scopeKey)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, IPushRegistrationWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = scopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = ((IPushRegistrationWorkspaceSession)session).UnregisterPushAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}
