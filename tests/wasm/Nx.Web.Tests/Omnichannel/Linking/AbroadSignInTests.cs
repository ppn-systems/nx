// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.Components.Omnichannel;
using Nx.Web.Pages.Organization;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

/// <summary>A sign-in from a server abroad without a proxy is warned about and confirmed, never blocked for good.</summary>
public sealed class AbroadSignInTests : IDisposable
{
    private static readonly Guid s_office = Guid.CreateVersion7();
    private static readonly Guid s_account = Guid.CreateVersion7();

    private readonly IChannelAccountSocketClient _client = Substitute.For<IChannelAccountSocketClient>();
    private readonly QrLoginFlow _flow;
    private Action<QrLoginSnapshot>? _emit;

    public AbroadSignInTests()
    {
        _ = this._client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(c => this._emit = c)).Returns(Substitute.For<IDisposable>());
        _ = this._client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        _ = this._client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        this.ServerIn("US");
        this._flow = new QrLoginFlow(() => this._client, new FakeTimeProvider(), static () => Task.CompletedTask);
    }

    public void Dispose() => this._flow.Dispose();

    private int Starts => this._client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelAccountSocketClient.StartQrLoginAsync));

    private static ListEgressProxiesOutcome List(string country, OpStatus status = OpStatus.Ok)
        => new(status, [new(s_office, "Office", EgressProxyKind.Http, "proxy.example.com", 8080, false, 0, EgressProxyCheckOutcome.None, 0)], true, country);

    private void ServerIn(string country) => this.Answer(Task.FromResult(List(country)));

    private void Answer(Task<ListEgressProxiesOutcome> answer)
        => _ = this._client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(answer);

    private void Open(bool existing, Guid assigned = default)
    {
        this._flow.Open(ChannelKind.ZaloPersonal, existing ? s_account : Guid.Empty, existing ? "Shop" : string.Empty, assigned);
        this._flow.Acknowledged = true;
    }

    private void Fail(QrLoginFailure failure)
        => this._emit!(new QrLoginSnapshot(this._flow.LoginId, QrLoginStatus.Failed, string.Empty, 0, string.Empty, failure));

    private async Task RefusedAsync(bool existing, QrLoginFailure failure = QrLoginFailure.ProviderRefused)
    {
        this.Open(existing);
        this._flow.AcknowledgedAbroad = true;
        await this._flow.StartAsync().ConfigureAwait(true);
        this.Fail(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FromAbroadWithoutProxy_WarnsAndWaitsForTheTick(bool existing)
    {
        this.Open(existing);

        Assert.True(this._flow.ShowsAbroadNotice);
        Assert.False(this._flow.CanStart);
        await this._flow.StartAsync().ConfigureAwait(true);
        Assert.Equal(0, this.Starts);

        this._flow.AcknowledgedAbroad = true;
        Assert.True(this._flow.CanStart);
        await this._flow.StartAsync().ConfigureAwait(true);
        Assert.Equal(1, this.Starts);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "VN")]
    [InlineData(true, "VN")]
    [InlineData(false, "vn")]
    public void UnknownOrHomeCountry_HasNoNotice(bool existing, string country)
    {
        this.ServerIn(country);

        this.Open(existing);

        Assert.False(this._flow.ShowsAbroadNotice);
        Assert.True(this._flow.CanStart);
    }

    [Fact]
    public void ExistingAccountWithAProxy_HasNoNotice()
    {
        this.Open(existing: true, assigned: s_office);

        Assert.False(this._flow.ShowsAbroadNotice);
        Assert.True(this._flow.CanStart);
    }

    [Fact]
    public void ChoosingAProxyHidesTheNotice_AndDroppingItShowsItUnticked()
    {
        this.Open(existing: false);
        this._flow.AcknowledgedAbroad = true;

        this._flow.ProxyId = s_office;
        Assert.False(this._flow.ShowsAbroadNotice);
        Assert.True(this._flow.CanStart);

        this._flow.ProxyId = Guid.Empty;
        Assert.True(this._flow.ShowsAbroadNotice);
        Assert.False(this._flow.AcknowledgedAbroad);
        Assert.False(this._flow.CanStart);
    }

    [Fact]
    public async Task OpeningAgain_StartsUnticked()
    {
        this.Open(existing: false);
        this._flow.AcknowledgedAbroad = true;
        await this._flow.CloseAsync().ConfigureAwait(true);

        this.Open(existing: false);

        Assert.False(this._flow.AcknowledgedAbroad);
        Assert.False(this._flow.CanStart);
    }

    [Theory]
    [InlineData(OpStatus.Ok)]
    [InlineData(OpStatus.Unavailable)]
    public async Task ExistingAccount_WaitsForTheRead_AndAFailedReadDoesNotStopIt(OpStatus status)
    {
        TaskCompletionSource<ListEgressProxiesOutcome> held = new();
        this.Answer(held.Task);
        this.Open(existing: true);
        Assert.False(this._flow.CanStart);

        // From a pool thread, so that what waits for the answer has run when this returns.
        await Task.Run(() => held.SetResult(List("US", status))).ConfigureAwait(true);

        bool read = status == OpStatus.Ok;
        Assert.Equal(read, this._flow.ShowsAbroadNotice);
        Assert.Equal(!read, this._flow.CanStart);
    }

    [Fact]
    public async Task ForgottenList_IsReadAgainForAnExistingAccount()
    {
        this.Open(existing: true);
        this._flow.Proxies.Clear();
        Assert.False(this._flow.ShowsAbroadNotice);

        await this._flow.ReadProxiesAsync().ConfigureAwait(true);

        Assert.True(this._flow.ShowsAbroadNotice);
    }

    [Theory]
    [InlineData(false, QrLoginFailure.ProviderRefused)]
    [InlineData(false, QrLoginFailure.SessionNotConfirmed)]
    [InlineData(true, QrLoginFailure.ProviderRefused)]
    public async Task RefusedFromAbroad_AddsTheAdvice(bool existing, QrLoginFailure failure)
    {
        await this.RefusedAsync(existing, failure).ConfigureAwait(true);

        Assert.True(this._flow.ShowsAbroadAdvice);
        Assert.Equal("US/Channels_Kind_Zalo", this._flow.AbroadAdviceText(static key => key == "Channels_Login_Abroad_Refused" ? "{1}/{0}" : key));
    }

    [Theory]
    [InlineData(QrLoginFailure.ProviderUnreachable)]
    [InlineData(QrLoginFailure.ProxyUnavailable)]
    [InlineData(QrLoginFailure.Interrupted)]
    public async Task AnotherFailure_HasNoAdvice_AndRetryStartsAtOnce(QrLoginFailure failure)
    {
        await this.RefusedAsync(existing: false, failure).ConfigureAwait(true);

        Assert.False(this._flow.ShowsAbroadAdvice);
        await this._flow.RetryAsync().ConfigureAwait(true);
        Assert.Equal(2, this.Starts);
    }

    [Theory]
    [InlineData("VN", false)]
    [InlineData("US", true)]
    public async Task RefusedAtHomeOrThroughAProxy_HasNoAdvice(string country, bool proxied)
    {
        this.ServerIn(country);
        this.Open(existing: false);
        this._flow.ProxyId = proxied ? s_office : Guid.Empty;
        await this._flow.StartAsync().ConfigureAwait(true);

        this.Fail(QrLoginFailure.ProviderRefused);

        Assert.False(this._flow.ShowsAbroadAdvice);
        await this._flow.RetryAsync().ConfigureAwait(true);
        Assert.Equal(2, this.Starts);
    }

    [Fact]
    public async Task RetryOfARefusedNewAccount_GoesBackToTheFirstStep_WithTheTicksKept()
    {
        await this.RefusedAsync(existing: false).ConfigureAwait(true);

        await this._flow.RetryAsync().ConfigureAwait(true);

        Assert.Equal(QrLoginPhase.Warning, this._flow.Phase);
        Assert.True(this._flow.Acknowledged);
        Assert.True(this._flow.AcknowledgedAbroad);
        Assert.True(this._flow.CanStart);
        Assert.Equal(1, this.Starts);
    }

    [Fact]
    public async Task RetryOfARefusedExistingAccount_StartsAtOnce()
    {
        await this.RefusedAsync(existing: true).ConfigureAwait(true);

        await this._flow.RetryAsync().ConfigureAwait(true);

        Assert.Equal(QrLoginPhase.Starting, this._flow.Phase);
        Assert.Equal(2, this.Starts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenderedDialog_LinksTheProxyPage_OrNamesChangeProxy(bool existing)
    {
        using ChannelAccountsScreen screen = new(() => this._client, static _ => true, new FakeTimeProvider());
        screen.QrLogin.Open(ChannelKind.ZaloPersonal, existing ? s_account : Guid.Empty, existing ? "Shop" : string.Empty);
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(screen);
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(typeof(Settings).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable rendererScope = renderer.ConfigureAwait(true);

        string html = await renderer.Dispatcher
            .InvokeAsync(async () => (await renderer.RenderComponentAsync<QrLoginDialog>().ConfigureAwait(true)).ToHtmlString())
            .ConfigureAwait(true);

        Assert.Contains("id=\"qr-login-abroad-ack\"", html, StringComparison.Ordinal);
        Assert.Equal(!existing, html.Contains("Channels_Login_Abroad_Proxies", StringComparison.Ordinal));
        Assert.Equal(existing, html.Contains("id=\"qr-login-abroad-assign\"", StringComparison.Ordinal));
    }
}
