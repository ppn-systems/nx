// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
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

/// <summary>Where a proxy may be chosen, nothing is sent before the list of proxies was read.</summary>
public sealed class ProxySignInTests : IAsyncDisposable
{
    private static readonly Guid s_office = Guid.CreateVersion7();

    private readonly IChannelAccountSocketClient _client = ChannelTestSupport.ClientWithAccounts();
    private readonly List<IAsyncDisposable> _scopes = [];
    private readonly ChannelAccountsScreen _screen;
    private IChannelAccountSocketClient? _live;
    private Action<QrLoginSnapshot>? _emit;

    public ProxySignInTests()
    {
        this._live = this._client;
        Prepare(this._client);
        _ = this._client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(c => this._emit = c)).Returns(Substitute.For<IDisposable>());
        this._screen = new ChannelAccountsScreen(() => this._live, static _ => true, new FakeTimeProvider());
    }

    private QrLoginFlow Flow => this._screen.QrLogin;

    public async ValueTask DisposeAsync()
    {
        for (int i = this._scopes.Count - 1; i >= 0; i--)
        {
            await this._scopes[i].DisposeAsync().ConfigureAwait(false);
        }

        this._screen.Dispose();
    }

    private static void Prepare(IChannelAccountSocketClient client)
    {
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        _ = client.CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = client.SetChannelAccountProxyAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Proxies(true)));
    }

    private static ListEgressProxiesOutcome Proxies(bool some)
        => new(OpStatus.Ok, some ? [new(s_office, "Office", EgressProxyKind.Http, "proxy.example.com", 8080, false, 0, EgressProxyCheckOutcome.None, 0)] : [], true);

    private static ListEgressProxiesOutcome Refused() => new(OpStatus.Unavailable, [], true);

    // From a pool thread, so that what waits for the answer has run when this returns.
    private static Task AnswerAsync(Action answer) => Task.Run(answer);

    private void ProxiesAnswer(params Task<ListEgressProxiesOutcome>[] answers)
        => this._client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(answers[0], answers[1..]);

    private int Starts()
    {
        int starts = 0;
        foreach (NSubstitute.Core.ICall call in this._client.ReceivedCalls())
        {
            starts += call.GetMethodInfo().Name == nameof(IChannelAccountSocketClient.StartQrLoginAsync) ? 1 : 0;
        }

        return starts;
    }

    private void OpenNew()
    {
        this.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        this.Flow.Acknowledged = true;
    }

    private void Fail()
        => this._emit!(new QrLoginSnapshot(this.Flow.LoginId, QrLoginStatus.Failed, string.Empty, 0, string.Empty));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewSignIn_StartsOnlyOnceTheListIsRead_EmptyOrNot(bool some)
    {
        TaskCompletionSource<ListEgressProxiesOutcome> held = new();
        this.ProxiesAnswer(held.Task);
        this.OpenNew();

        Assert.False(this.Flow.CanStart);
        await this.Flow.StartAsync();
        Assert.Equal((QrLoginPhase.Warning, 0), (this.Flow.Phase, this.Starts()));

        await AnswerAsync(() => held.SetResult(Proxies(some)));

        Assert.True(this.Flow.CanStart);
        await this.Flow.StartAsync();
        Assert.Equal(1, this.Starts());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewSignIn_AfterAFailedRead_WaitsForOneThatSucceeds(bool readBefore)
    {
        if (readBefore)
        {
            await this._screen.Proxies.LoadAsync();
        }

        TaskCompletionSource<ListEgressProxiesOutcome> retry = new();
        this.ProxiesAnswer(Task.FromResult(Refused()), retry.Task);
        this.OpenNew();

        Assert.False(this.Flow.CanStart);

        Task read = this._screen.Proxies.LoadAsync();
        Assert.False(this.Flow.CanStart);
        await AnswerAsync(() => retry.SetResult(Proxies(true)));
        await read.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(this.Flow.CanStart);
    }

    [Fact]
    public async Task TryAgain_WithoutTheList_GoesBackToTheChoice_AndSendsNothing()
    {
        this.OpenNew();
        this.Flow.ProxyId = s_office;
        await this.Flow.StartAsync();
        this.Fail();
        this._screen.Proxies.Clear();
        TaskCompletionSource<ListEgressProxiesOutcome> held = new();
        this.ProxiesAnswer(held.Task);

        Task retry = this.Flow.RetryAsync();

        Assert.Equal((QrLoginPhase.Warning, false, 1), (this.Flow.Phase, this.Flow.CanStart, this.Starts()));
        held.SetResult(Proxies(true));
        await retry.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(this.Flow.CanStart);
        await this.Flow.StartAsync();
        _ = await this._client.Received(2).StartQrLoginAsync(ChannelKind.ZaloPersonal, Guid.Empty, s_office, Arg.Any<CancellationToken>());
    }

    // A login the connector still holds, and a "try again" whose cancel is not answered yet.
    private async Task<(Task Retry, TaskCompletionSource<OpStatus> Cancel)> RetryWithTheCancelOutAsync()
    {
        this.OpenNew();
        await this.Flow.StartAsync().ConfigureAwait(false);
        this.Flow.OnConnectionReplaced();
        TaskCompletionSource<OpStatus> cancel = new();
        _ = this._client.CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(cancel.Task);
        return (this.Flow.RetryAsync(), cancel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryAgain_OvertakenByAnotherDialog_SendsNothingForIt(bool forAnAccount)
    {
        (Task retry, TaskCompletionSource<OpStatus> cancel) = await this.RetryWithTheCancelOutAsync();

        await this.Flow.CloseAsync();
        this.Flow.Open(ChannelKind.ZaloPersonal, forAnAccount ? Guid.CreateVersion7() : Guid.Empty, "Shop");
        await AnswerAsync(() => cancel.SetResult(OpStatus.Ok));
        await retry.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((QrLoginPhase.Warning, false, 1), (this.Flow.Phase, this.Flow.Acknowledged, this.Starts()));
    }

    [Fact]
    public async Task TryAgain_PressedTwice_SendsOneStart()
    {
        (Task first, TaskCompletionSource<OpStatus> cancel) = await this.RetryWithTheCancelOutAsync();
        Task second = this.Flow.RetryAsync();

        await AnswerAsync(() => cancel.SetResult(OpStatus.Ok));
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((QrLoginPhase.Starting, 2), (this.Flow.Phase, this.Starts()));
    }

    [Fact]
    public async Task AStartAnsweredForADialogOpenedOver_IsCancelledAndChangesNothing()
    {
        TaskCompletionSource<StartQrLoginOutcome> held = new();
        _ = this._client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(held.Task);
        this.OpenNew();
        Task start = this.Flow.StartAsync();
        this.Flow.Open(ChannelKind.ZaloPersonal, Guid.CreateVersion7(), "Shop");
        Guid late = Guid.CreateVersion7();

        await AnswerAsync(() => held.SetResult(new StartQrLoginOutcome(OpStatus.Ok, late)));
        await start.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((QrLoginPhase.Warning, Guid.Empty), (this.Flow.Phase, this.Flow.LoginId));
        _ = await this._client.Received(1).CancelQrLoginAsync(late, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignInAgainThroughItsOwnProxy_DoesNotWaitForTheList()
    {
        this.ProxiesAnswer(new TaskCompletionSource<ListEgressProxiesOutcome>().Task);
        Guid account = Guid.CreateVersion7();
        this.Flow.Open(ChannelKind.ZaloPersonal, account, "Shop", s_office);
        this.Flow.Acknowledged = true;

        Assert.True(this.Flow.CanStart);
        await this.Flow.StartAsync();
        this.Fail();
        await this.Flow.RetryAsync();

        _ = await this._client.Received(2).StartQrLoginAsync(ChannelKind.ZaloPersonal, account, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ANewConnection_ReadsTheListAgainForTheOpenDialog()
    {
        await this._screen.SyncAsync();
        this.OpenNew();
        IChannelAccountSocketClient next = ChannelTestSupport.ClientWithAccounts();
        Prepare(next);
        this._live = next;

        await this._screen.SyncAsync();

        _ = await next.Received(1).ListEgressProxiesAsync(Arg.Any<CancellationToken>());
        Assert.True(this.Flow.CanStart);
    }

    [Fact]
    public async Task ANewConnection_ReadsNoProxiesWhenNoDialogOffersThem()
    {
        await this._screen.SyncAsync();
        await this.Flow.ReadProxiesAsync();
        _ = await this._client.DidNotReceive().ListEgressProxiesAsync(Arg.Any<CancellationToken>());

        // An account with its own proxy needs neither a choice nor the server's country.
        this.Flow.Open(ChannelKind.ZaloPersonal, Guid.CreateVersion7(), "Shop", s_office);
        this._client.ClearReceivedCalls();
        await this.Flow.ReadProxiesAsync();
        _ = await this._client.DidNotReceive().ListEgressProxiesAsync(Arg.Any<CancellationToken>());

        this.OpenNew();
        await this.Flow.CloseAsync();
        this._client.ClearReceivedCalls();
        await this.Flow.ReadProxiesAsync();
        _ = await this._client.DidNotReceive().ListEgressProxiesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangeDialog_SavesOnlyAChoiceFromAListThatWasRead()
    {
        ChannelAccountSnapshot account = ChannelTestSupport.Account("Shop", ChannelAccountState.Active);
        await this._screen.ProxyChange.OpenAsync(account);
        this._screen.ProxyChange.Selected = s_office;
        Assert.True(this._screen.ProxyChange.CanSave);

        TaskCompletionSource<ListEgressProxiesOutcome> held = new();
        this.ProxiesAnswer(held.Task, Task.FromResult(Proxies(true)));
        Task read = this._screen.Proxies.LoadAsync();
        Assert.False(this._screen.ProxyChange.CanSave);
        held.SetException(new TimeoutException());
        await read.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(this._screen.ProxyChange.CanSave);
        Assert.False(await this._screen.ProxyChange.SaveAsync());
        _ = await this._client.DidNotReceive().SetChannelAccountProxyAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        await this._screen.Proxies.LoadAsync();
        Assert.True(await this._screen.ProxyChange.SaveAsync());
    }

    [Theory]
    [InlineData(OpStatus.Ok, true, false)]
    [InlineData(OpStatus.Ok, true, true)]
    [InlineData(OpStatus.Ok, false, true)]
    [InlineData(OpStatus.Unavailable, true, false)]
    [InlineData(OpStatus.Unavailable, true, true)]
    [InlineData(OpStatus.Unavailable, false, true)]
    public async Task ChangeAnsweredForADialogThatIsGone_LeavesTheNewOneAlone(OpStatus answer, bool closed, bool reopened)
    {
        ChannelAccountSnapshot first = ChannelTestSupport.Account("Shop", ChannelAccountState.Active);
        ChannelAccountSnapshot second = ChannelTestSupport.Account("Kho", ChannelAccountState.Active);
        TaskCompletionSource<OpStatus> held = new();
        _ = this._client.SetChannelAccountProxyAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(held.Task);
        await this._screen.ProxyChange.OpenAsync(first);
        this._screen.ProxyChange.Selected = s_office;
        Task<bool> save = this._screen.ProxyChange.SaveAsync();

        if (closed)
        {
            this._screen.ProxyChange.Close();
        }

        if (reopened)
        {
            await this._screen.ProxyChange.OpenAsync(second);
            this._screen.ProxyChange.Selected = s_office;
        }

        this._client.ClearReceivedCalls();
        bool enabledAgain = false;
        this._screen.ProxyChange.Changed += () => enabledAgain |= this._screen.ProxyChange.CanSave;
        await AnswerAsync(() => held.SetResult(answer));

        Assert.Equal(answer == OpStatus.Ok, await save.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(reopened ? second : null, this._screen.ProxyChange.Account);
        Assert.Null(this._screen.ProxyChange.ErrorKey);
        Assert.Equal(reopened, enabledAgain);
        _ = await this._client.Received(answer == OpStatus.Ok ? 1 : 0).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RenderedSignInDialog_DisablesStart_UntilTheListIsRead()
    {
        TaskCompletionSource<ListEgressProxiesOutcome> first = new();
        TaskCompletionSource<ListEgressProxiesOutcome> retry = new();
        this.ProxiesAnswer(first.Task, retry.Task);
        this.OpenNew();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<QrLoginDialog>().ConfigureAwait(true);

        Assert.True(await DisabledAsync(renderer, root, "qr-login-start").ConfigureAwait(true));

        first.SetResult(Refused());
        string html = await UntilAsync(renderer, root, h => h.Contains("State_Retry", StringComparison.Ordinal)).ConfigureAwait(true);
        Assert.Contains("Error_Unavailable", html, StringComparison.Ordinal);
        Assert.True(await DisabledAsync(renderer, root, "qr-login-start").ConfigureAwait(true));

        Task read = renderer.Dispatcher.InvokeAsync(this._screen.Proxies.LoadAsync);
        Assert.True(await DisabledAsync(renderer, root, "qr-login-start").ConfigureAwait(true));
        retry.SetResult(Proxies(true));
        await read.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, static h => !Disabled(h, "qr-login-start")).ConfigureAwait(true);
    }

    [Fact]
    public async Task RenderedChangeDialog_DisablesSave_WhileTheListIsNotRead()
    {
        ChannelAccountSnapshot account = ChannelTestSupport.Account("Shop", ChannelAccountState.Active) with { EgressProxyId = s_office };
        await this._screen.ProxyChange.OpenAsync(account);
        this._screen.ProxyChange.Selected = Guid.Empty;
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<AccountProxyDialog>().ConfigureAwait(true);
        Assert.False(await DisabledAsync(renderer, root, "account-proxy-save").ConfigureAwait(true));

        this.ProxiesAnswer(Task.FromResult(Refused()));
        await renderer.Dispatcher.InvokeAsync(this._screen.Proxies.LoadAsync).ConfigureAwait(true);

        _ = await UntilAsync(renderer, root, static h => Disabled(h, "account-proxy-save")).ConfigureAwait(true);
    }

    private static bool Disabled(string html, string id)
    {
        int from = html.IndexOf("id=\"" + id + "\"", StringComparison.Ordinal);
        Assert.True(from >= 0, id);
        return html[from..html.IndexOf('>', from)].Contains(" disabled", StringComparison.Ordinal);
    }

    private static async Task<bool> DisabledAsync(HtmlRenderer renderer, HtmlRootComponent root, string id)
        => Disabled(await renderer.Dispatcher.InvokeAsync(root.ToHtmlString).ConfigureAwait(true), id);

    private static async Task<string> UntilAsync(HtmlRenderer renderer, HtmlRootComponent root, Func<string, bool> holds)
    {
        Stopwatch waited = Stopwatch.StartNew();
        string html = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString).ConfigureAwait(true);
        while (!holds(html) && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(10).ConfigureAwait(true);
            html = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString).ConfigureAwait(true);
        }

        Assert.True(holds(html), html);
        return html;
    }

    private async Task<(HtmlRenderer Renderer, HtmlRootComponent Root)> RenderAsync<TDialog>()
        where TDialog : IComponent
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(this._screen);
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(typeof(Settings).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        ServiceProvider provider = services.BuildServiceProvider();
        this._scopes.Add(provider);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        this._scopes.Add(renderer);
        HtmlRootComponent root = await renderer.Dispatcher.InvokeAsync(renderer.BeginRenderingComponent<TDialog>).ConfigureAwait(true);
        return (renderer, root);
    }
}
