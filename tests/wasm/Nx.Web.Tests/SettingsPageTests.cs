// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Web.ViewModels.Screens;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Drives the real settings page through a save the server refuses.</summary>
public sealed class SettingsPageTests
{
    private const string CheckboxId = "settings-chat-receipts";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSave_RecreatesTheCheckboxWithTheServerValue(bool serverValue)
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"])));
        _ = session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, serverValue));
        _ = session.Settings.SetChatReceiptsEnabledAsync(!serverValue, Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);
        SessionFactoryFake factory = new();
        factory.Enqueue(session);
        InMemoryVault vault = new() { Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner") };
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", factory, vault, new RecordingLock(), new FakeTimeProvider(), InMemoryServerKeyStore.ConfiguredTrust(options));
        await using ConfiguredAsyncDisposable adminScope = admin.ConfigureAwait(true);
        await admin.StartAsync().ConfigureAwait(true);

        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(Substitute.For<IJSRuntime>());
        _ = services.AddSingleton(Substitute.For<IFileTransfer>());
        _ = services.AddPortraits();
        _ = services.AddSingleton(new StorageOptions());
        _ = services.AddSingleton(Substitute.For<INavigationInterception>());
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        // The page's browser services are internal to the portal; the container can still build them.
        _ = services.AddSingleton(typeof(Settings).Assembly.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(typeof(Settings).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        using RecordingRenderer renderer = new(provider, NullLoggerFactory.Instance);

        await renderer.Dispatcher.InvokeAsync(renderer.RenderPageAsync<Settings>).ConfigureAwait(true);
        Assert.Equal(serverValue, Assert.Single(renderer.InsertedCheckboxes).Checked);
        ulong change = renderer.InsertedCheckboxes[0].ChangeHandlerId;
        renderer.InsertedCheckboxes.Clear();

        await renderer.ChangeAsync(change, !serverValue).ConfigureAwait(true);

        _ = await session.Settings.Received(1).SetChatReceiptsEnabledAsync(!serverValue, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        // The browser already flipped the box, so only a new element shows the server's value again.
        Assert.Equal(serverValue, Assert.Single(renderer.InsertedCheckboxes).Checked);
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/");

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    private sealed record Checkbox(bool Checked, ulong ChangeHandlerId);

    /// <summary>A renderer that records each settings checkbox a render batch inserts as a new element.</summary>
    [SuppressMessage("Usage", "BL0006", Justification = "Only the render batch shows whether an element is new; no public API raises a DOM event or exposes it.")]
    private sealed class RecordingRenderer(IServiceProvider services, ILoggerFactory loggers) : Renderer(services, loggers)
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public List<Checkbox> InsertedCheckboxes { get; } = [];

        public Task RenderPageAsync<TPage>()
            where TPage : IComponent
            => this.RenderRootComponentAsync(this.AssignRootComponentId(this.InstantiateComponent(typeof(TPage))));

        public Task ChangeAsync(ulong handler, bool value)
            => this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(handler, null, new ChangeEventArgs { Value = value }));

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            // An attribute update carries only the changed attribute; the id appears only with a whole new element.
            RenderTreeFrame[] frames = renderBatch.ReferenceFrames.Array;
            for (int i = 0; i < renderBatch.ReferenceFrames.Count; i++)
            {
                if (frames[i].FrameType != RenderTreeFrameType.Element || frames[i].ElementName != "input")
                {
                    continue;
                }

                string? id = null;
                bool isChecked = false;
                ulong handler = 0;
                for (int j = i + 1; j < renderBatch.ReferenceFrames.Count && frames[j].FrameType == RenderTreeFrameType.Attribute; j++)
                {
                    string name = frames[j].AttributeName;
                    if (name == "id")
                    {
                        id = frames[j].AttributeValue as string;
                    }
                    else if (name == "checked")
                    {
                        isChecked = true;
                    }
                    else if (name == "onchange")
                    {
                        handler = frames[j].AttributeEventHandlerId;
                    }
                }

                if (id == CheckboxId)
                {
                    this.InsertedCheckboxes.Add(new Checkbox(isChecked, handler));
                }
            }

            return Task.CompletedTask;
        }
    }
}
