// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.Layout;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The forced password change can be left: the form has a sign-out button.</summary>
public sealed class ChangePasswordFormTests
{
    [Fact]
    public async Task SignOutButton_SignsTheAdministratorOut()
    {
        Guid member = Guid.CreateVersion7();
        Guid deviceSession = Guid.CreateVersion7();
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_signin", Guid.CreateVersion7(), member, deviceSession, "Owner", ["owner"], ["*"], true, string.Empty)));
        SessionFactoryFake factory = new();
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
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        using ButtonRenderer renderer = new(provider, NullLoggerFactory.Instance);
        await renderer.Dispatcher.InvokeAsync(renderer.RenderFormAsync).ConfigureAwait(true);

        await renderer.ClickAsync().ConfigureAwait(true);

        Assert.Equal(AdminState.SignedOut, admin.State);
        _ = await session.DeviceSessions.Received(1).RevokeDeviceSessionAsync(member, deviceSession, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    /// <summary>A renderer that remembers the click handler of the sign-out button.</summary>
    [SuppressMessage("Usage", "BL0006", Justification = "No public API raises a DOM event on a rendered element.")]
    private sealed class ButtonRenderer(IServiceProvider services, ILoggerFactory loggers) : Renderer(services, loggers)
    {
        private ulong _handler;

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task RenderFormAsync()
            => this.RenderRootComponentAsync(this.AssignRootComponentId(this.InstantiateComponent(typeof(ChangePasswordForm))));

        public Task ClickAsync()
            => this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(this._handler, null, new MouseEventArgs()));

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            RenderTreeFrame[] frames = renderBatch.ReferenceFrames.Array;
            for (int i = 0; i < renderBatch.ReferenceFrames.Count; i++)
            {
                if (frames[i].FrameType != RenderTreeFrameType.Element || frames[i].ElementName != "button")
                {
                    continue;
                }

                bool signOut = false;
                ulong handler = 0;
                for (int j = i + 1; j < renderBatch.ReferenceFrames.Count && frames[j].FrameType == RenderTreeFrameType.Attribute; j++)
                {
                    signOut |= (frames[j].AttributeName == "id") && ((frames[j].AttributeValue as string) == "cp-sign-out");
                    if (frames[j].AttributeName == "onclick")
                    {
                        handler = frames[j].AttributeEventHandlerId;
                    }
                }

                if (signOut)
                {
                    this._handler = handler;
                }
            }

            return Task.CompletedTask;
        }
    }
}
