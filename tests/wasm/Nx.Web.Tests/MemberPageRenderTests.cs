// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Web.ViewModels.Screens;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Renders the real member page over a real <see cref="AdminSession"/>. Without resources a text is its key.</summary>
public sealed class MemberPageRenderTests : IAsyncLifetime
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();

    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly FakeTimeProvider _time = new();
    private readonly List<AdminSession> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task AllRights_ShowsActionsDevicesAndActivity()
    {
        _ = this.Enqueue(["*", AdminPermissions.EraseMember]);

        string html = await RenderAsync(await this.SignInAsync().ConfigureAwait(true), s_other.ToString()).ConfigureAwait(true);

        foreach (string expected in new[] { "act-edit", "act-roles", "act-reset", "act-export", "act-lock", "act-erase", "member-end-all", "act-revoke", "member-audit-table", "An" })
        {
            Assert.Contains(expected, html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ReadOnlyRights_ShowNoControlTheMemberMayNotUse()
    {
        _ = this.Enqueue([AdminPermissions.MemberRead]);

        string html = await RenderAsync(await this.SignInAsync().ConfigureAwait(true), s_other.ToString()).ConfigureAwait(true);

        Assert.Contains("member-facts", html, StringComparison.Ordinal);
        foreach (string absent in new[] { "member-actions", "sessions-table", "member-end-all", "member-audit-table" })
        {
            Assert.DoesNotContain(absent, html, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("not-a-member-id")]
    [InlineData("00000000-0000-7000-8000-000000000001")]
    public async Task UnknownId_SaysSo(string id)
    {
        _ = this.Enqueue(["*"]);

        string html = await RenderAsync(await this.SignInAsync().ConfigureAwait(true), id).ConfigureAwait(true);

        Assert.Contains("member-not-found", html, StringComparison.Ordinal);
        Assert.DoesNotContain("member-facts", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reconnect_LoadsEveryPartOnce()
    {
        ISocketSession first = this.Enqueue(["*"]);
        ISocketSession second = this.Enqueue(["*"]);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        using ServiceProvider provider = Services(admin);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Member.MemberIdText)] = s_other.ToString() });
        _ = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Member>(parameters)).ConfigureAwait(true);
        TaskCompletionSource reloaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        second.Compliance.When(c => c.ListAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.TargetMemberId == s_other), Arg.Any<CancellationToken>()))
            .Do(_ => reloaded.TrySetResult());

        _ = first.IsNegotiated.Returns(false);
        // The monitor's timer may not exist yet, so time moves until the page asks again.
        for (int step = 0; step < 1000 && !reloaded.Task.IsCompleted; step++)
        {
            this._time.Advance(TimeSpan.FromSeconds(3));
            await Task.Delay(10).ConfigureAwait(true);
        }

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await renderer.Dispatcher.InvokeAsync(static () => { }).ConfigureAwait(true);
        _ = await second.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await second.DeviceSessions.Received(1).ListMemberDeviceSessionsAsync(s_other, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await second.Compliance.Received(2).ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SignOutAllDevices_Ok_SignsThisBrowserOut()
    {
        ISocketSession client = this.Enqueue(["*"]);
        _ = client.DeviceSessions.SignOutSessionAsync(true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await admin.SignOutAllDevicesAsync().ConfigureAwait(true));

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Null(this._vault.Local);
    }

    [Fact]
    public async Task SignOutAllDevices_Refused_StaysSignedIn()
    {
        ISocketSession client = this.Enqueue(["*"]);
        _ = client.DeviceSessions.SignOutSessionAsync(true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await admin.SignOutAllDevicesAsync().ConfigureAwait(true));

        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this._vault.Local);
    }

    [Fact]
    public async Task SignOutAllDevices_ConnectionDropped_StaysSignedIn()
    {
        ISocketSession client = this.Enqueue(["*"]);
        _ = client.DeviceSessions.SignOutSessionAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OpStatus>(new OperationCanceledException()));
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, await admin.SignOutAllDevicesAsync().ConfigureAwait(true));

        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.NotNull(this._vault.Local);
    }

    private static ServiceProvider Services(AdminSession admin)
    {
        Assembly portal = typeof(Member).Assembly;
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(Substitute.For<IJSRuntime>());
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => null, admin.Can, () => admin.IsOrganizationAdmin, new FakeTimeProvider()));
        _ = services.AddSingleton(Substitute.For<IFileTransfer>());
        _ = services.AddPortraits();
        _ = services.AddSingleton(new StorageOptions());
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        return services.BuildServiceProvider();
    }

    private static async Task<string> RenderAsync(AdminSession admin, string memberId)
    {
        using ServiceProvider provider = Services(admin);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Member.MemberIdText)] = memberId });
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root = await renderer.RenderComponentAsync<Member>(parameters).ConfigureAwait(true);
            await root.QuiescenceTask.ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);
    }

    private ISocketSession Enqueue(string[] permissions)
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Owner", permissions)));
        IReadOnlyList<AdminMemberSnapshot> members = [new(s_other, "An", "an@acme.test", MemberStatus.Active, false, [], 0, 1, 1)];
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        _ = session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, Array.Empty<Nx.Contracts.Identity.Roles.OrganizationRoleDefinitionWire>())));
        IReadOnlyList<DeviceSessionSnapshot> devices = [new(Guid.CreateVersion7(), "Phone", 1, 2, false)];
        _ = session.DeviceSessions.ListMemberDeviceSessionsAsync(s_other, Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, devices)));
        IReadOnlyList<AuditEntrySnapshot> none = [];
        _ = session.Compliance.ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, none, false)));
        this._factory.Enqueue(session);
        return session;
    }

    private async Task<AdminSession> SignInAsync()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_self.ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this._time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return admin;
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/members");
    }
}
