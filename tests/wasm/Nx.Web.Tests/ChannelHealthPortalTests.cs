// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.Layout;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>A customer channel that is down shows as down, and since when, everywhere the portal counts channels.</summary>
public sealed class ChannelHealthPortalTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly FakeTimeProvider _time = new(s_now);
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
    public async Task Attention_CountsADegradedAccountFromTheTenthMinute_WithNoNewEvent()
    {
        using ChannelAccountsScreen screen = await this.LoadedAsync(Row("A", ChannelAccountState.Degraded, TimeSpan.FromMinutes(9))).ConfigureAwait(true);
        Assert.Equal(0, screen.AttentionCount);

        this._time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, screen.AttentionCount);
        this._time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(1, screen.AttentionCount);
    }

    [Fact]
    public async Task Attention_CountsSignInAndUnservedAtOnce_AndNothingElse()
    {
        using ChannelAccountsScreen screen = await this.LoadedAsync(
            Row("relogin", ChannelAccountState.NeedsRelogin, TimeSpan.Zero),
            Row("unserved", ChannelAccountState.Active, TimeSpan.FromMinutes(5), unserved: true),
            Row("degraded, no moment", ChannelAccountState.Degraded, null),
            Row("connecting", ChannelAccountState.Connecting, TimeSpan.FromHours(1)),
            Row("disabled", ChannelAccountState.Disabled, null),
            Row("active", ChannelAccountState.Active, null)).ConfigureAwait(true);

        Assert.Equal(2, screen.AttentionCount);
        Assert.Equal(["relogin", "unserved"], screen.Rows.Take(2).Select(static r => r.DisplayName));
    }

    [Fact]
    public void RowBadge_UnservedAccount_SaysSoInPlaceOfItsState()
    {
        Assert.Equal(("danger", "Channels_State_Unserved"), ChannelAccountsScreen.RowBadge(Row("A", ChannelAccountState.Active, TimeSpan.Zero, unserved: true)));
        Assert.Equal(ChannelAccountsScreen.StateBadge(ChannelAccountState.Active), ChannelAccountsScreen.RowBadge(Row("A", ChannelAccountState.Active, null)));
    }

    [Fact]
    public void ConnectionLine_SaysSinceWhenADownAccountIsDown_OtherwiseWhenItLastConnected()
    {
        ChannelAccountSnapshot down = Row("A", ChannelAccountState.Degraded, TimeSpan.FromMinutes(1));
        ChannelAccountSnapshot healthy = Row("A", ChannelAccountState.Active, null);

        Assert.Equal(("Channels_DownSince", down.DownSinceUnixMs), ChannelAccountsScreen.ConnectionLine(down));
        Assert.Equal(("Channels_LastConnected", healthy.LastConnectedAtUnixMs), ChannelAccountsScreen.ConnectionLine(healthy));
        Assert.Equal(("Channels_NeverConnected", 0L), ChannelAccountsScreen.ConnectionLine(healthy with { LastConnectedAtUnixMs = 0 }));
    }

    [Fact]
    public async Task Overview_CountsUnservedApartFromActive_AndListsChannelsDownBesideSignIns()
    {
        using ChannelAccountsScreen channels = await this.LoadedAsync(
            Row("relogin", ChannelAccountState.NeedsRelogin, TimeSpan.Zero),
            Row("unserved", ChannelAccountState.Active, TimeSpan.FromMinutes(5), unserved: true),
            Row("degraded", ChannelAccountState.Degraded, TimeSpan.FromMinutes(10)),
            Row("fresh", ChannelAccountState.Degraded, TimeSpan.FromMinutes(9)),
            Row("active", ChannelAccountState.Active, null)).ConfigureAwait(true);
        ISocketSession session = Substitute.For<ISocketSession>();
        using StaffReminderWatch reminders = new(() => null, static _ => false, static () => false, this._time);
        OverviewScreen screen = new(() => session.Compliance, () => session.Members, () => session.Storage, () => session.CareReports, channels, reminders, node => node == AdminPermissions.ChannelAccountManage, this._time);

        Assert.Equal(new ChannelFigures(1, 0, 1, 0, DegradedForShort: 1), screen.ChannelFigures);
        Assert.Equal(
            [("Overview_Item_Relogin", "1"), ("Overview_Item_ChannelDown", "2")],
            screen.Attention.Select(static i => (i.TextKey, i.Count.Text)));
    }

    [Fact]
    public async Task ShellAndPages_ShowTheCountTheBadgeAndSinceWhen()
    {
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        using ChannelAccountsScreen channels = await this.LoadedAsync(
            Row("relogin", ChannelAccountState.NeedsRelogin, TimeSpan.FromMinutes(1)),
            Row("unserved", ChannelAccountState.Active, TimeSpan.FromMinutes(5), unserved: true),
            Row("fresh", ChannelAccountState.Degraded, TimeSpan.FromMinutes(9))).ConfigureAwait(true);

        string shell = await this.RenderAsync<MainLayout>(admin, channels).ConfigureAwait(true);
        string page = await this.RenderAsync<Channels>(admin, channels).ConfigureAwait(true);
        string overview = await this.RenderAsync<Overview>(admin, channels).ConfigureAwait(true);

        Assert.Matches("class=\"nav__badge\"[^>]*>2<", shell);
        Assert.Contains("id=\"relogin-notice\"", shell, StringComparison.Ordinal);
        Assert.Contains("Layout_ChannelNotice", shell, StringComparison.Ordinal);
        Assert.Contains("Channels_State_Unserved", page, StringComparison.Ordinal);
        Assert.Contains("Channels_Unserved_Help", page, StringComparison.Ordinal);
        Assert.Contains("Channels_DownSince", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Channels_LastConnected", page, StringComparison.Ordinal);
        Assert.Contains("Overview_Item_ChannelDown", overview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShellBanner_SaysHowManyChannelsNeedAttention_WithoutSpeakingOfSignInOnly()
    {
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        using ChannelAccountsScreen channels = await this.LoadedAsync(
            Row("relogin", ChannelAccountState.NeedsRelogin, TimeSpan.FromMinutes(1)),
            Row("unserved", ChannelAccountState.Active, TimeSpan.FromMinutes(5), unserved: true),
            Row("fine", ChannelAccountState.Active, null)).ConfigureAwait(true);
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            string shell = await this.RenderAsync<MainLayout>(admin, channels, translated: true).ConfigureAwait(true);

            Assert.Matches("role=\"alert\">\\s*<span[^>]*>2 ", shell);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static ChannelAccountSnapshot Row(string name, ChannelAccountState state, TimeSpan? downFor, bool unserved = false)
        => ChannelTestSupport.Account(name, state) with
        {
            DownSinceUnixMs = downFor is { } age ? (s_now - age).ToUnixTimeMilliseconds() : 0,
            IsUnserved = unserved,
        };

    private async Task<ChannelAccountsScreen> LoadedAsync(params ChannelAccountSnapshot[] rows)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(rows);
        ChannelAccountsScreen screen = new(() => client, _ => true, this._time);
        await screen.SyncAsync().ConfigureAwait(true);
        return screen;
    }

    private async Task<string> RenderAsync<TComponent>(AdminSession admin, ChannelAccountsScreen channels, bool translated = false)
        where TComponent : IComponent
    {
        Assembly portal = typeof(Channels).Assembly;
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization(options => options.ResourcesPath = translated ? "Resources" : string.Empty);
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => null, admin.Can, () => admin.IsOrganizationAdmin, this._time));
        _ = services.AddSingleton(channels);
        _ = services.AddSingleton<TimeProvider>(this._time);
        _ = services.AddSingleton(Substitute.For<IJSRuntime>());
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.PortalBrand", throwOnError: true)!);
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            HtmlRootComponent root = await renderer.RenderComponentAsync<TComponent>().ConfigureAwait(true);
            await root.QuiescenceTask.ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);
    }

    private async Task<AdminSession> SignInAsync()
    {
        // The shell starts the session once more when it is first shown.
        this._factory.Enqueue(NewSignedInSession());
        this._factory.Enqueue(NewSignedInSession());
        this._vault.Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this._time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return admin;
    }

    private static ISocketSession NewSignedInSession()
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"])));
        return session;
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/channels");

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
        }
    }
}
