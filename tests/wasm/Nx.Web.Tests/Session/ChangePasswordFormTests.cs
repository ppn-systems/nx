// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Layout;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Session;

/// <summary>The forced password change can be left: the form has a sign-out button.</summary>
public sealed class ChangePasswordFormTests
{
    [Fact]
    public async Task SignOutButton_SignsTheAdministratorOut()
    {
        Guid member = Guid.CreateVersion7();
        Guid deviceSession = Guid.CreateVersion7();
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_signin", Guid.CreateVersion7(), member, deviceSession, "Owner", ["*"], true, string.Empty)));
        FakeSocketSessionFactory factory = new();
        factory.Enqueue(session);
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", factory, new InMemoryVault(), new RecordingLock(), new FakeTimeProvider(), InMemoryServerKeyStore.ConfiguredTrust(options));
        await using ConfiguredAsyncDisposable adminScope = admin.ConfigureAwait(true);
        await admin.StartAsync().ConfigureAwait(true);
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: true).ConfigureAwait(true);
        Assert.Equal(AdminState.MustChangePassword, admin.State);

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton(new Nx.Web.Services.PortalBrand());
        _ = services.AddSingleton(Substitute.For<IJSRuntime>());
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        using ButtonRenderer renderer = new(provider, NullLoggerFactory.Instance, "cp-sign-out");
        await renderer.Dispatcher.InvokeAsync(renderer.RenderAsync<ChangePasswordForm>).ConfigureAwait(true);

        await renderer.ClickAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        _ = await session.DeviceSessions.Received(1).RevokeDeviceSessionAsync(member, deviceSession, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}
