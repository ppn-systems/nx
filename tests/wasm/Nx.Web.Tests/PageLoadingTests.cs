// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.Components;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// What the pages show while an answer is out, once it is in and when it fails. Without resources a text is its key.
/// </summary>
public sealed class PageLoadingTests : IAsyncLifetime
{
    private const string Loading = "state--loading";
    private const string Failed = "state--error";

    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_an = Guid.CreateVersion7();
    private static readonly Guid s_list = Guid.CreateVersion7();

    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly ISocketSession _session = SessionFactoryFake.NewSession();
    private readonly List<IAsyncDisposable> _scopes = [];
    private string[] _permissions = ["*"];
    private IReadOnlyList<ChannelPresentation> _platforms = ChannelPresentationTable.All;
    private ServiceProvider? _lastProvider;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        for (int i = this._scopes.Count - 1; i >= 0; i--)
        {
            await this._scopes[i].DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Availability_ShowsLoading_UntilAgentsNamesAndListsAreIn()
    {
        TaskCompletionSource<ListAgentAvailabilityOutcome> agents = new();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> names = new();
        TaskCompletionSource<ListChannelAccountsOutcome> lists = new();
        _ = this._session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(agents.Task);
        _ = this._session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(names.Task);
        _ = this._session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(lists.Task);
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Availability>(ParameterView.Empty).ConfigureAwait(true);

        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-ready", html, StringComparison.Ordinal);

        agents.SetResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [new(s_an, AgentAvailability.Away, true, 0)]));
        html = await UntilAsync(renderer, root, "availability-agents").ConfigureAwait(true);

        // Nobody is ready, no name is here: neither is an answer yet.
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.Contains("id=\"availability-ready\">—<", WebUnescape(html), StringComparison.Ordinal);
        Assert.Contains("skeleton--row\" role=\"status\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Availability_Unnamed", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Availability_ReadyOnline", html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-nobody", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Availability_NoNames", html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-partial", html, StringComparison.Ordinal);

        names.SetResult((OpStatus.Ok, [new(s_an, "An", "an@acme.test", MemberStatus.Active, false, [], 0, 1, 1)]));
        html = await UntilAsync(renderer, root, ">An<").ConfigureAwait(true);

        // The agent lists are still out.
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-partial", html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-nobody", html, StringComparison.Ordinal);

        lists.SetResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], true));
        html = await UntilAsync(renderer, root, "availability-nobody").ConfigureAwait(true);

        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
        Assert.Contains("id=\"availability-ready\">0<", WebUnescape(html), StringComparison.Ordinal);
        Assert.Contains("Availability_ReadyOnline", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Availability_ChangedList_WarnsOnlyOnceItsReadFailed()
    {
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        Action<Guid>? pushed = null;
        _ = this._session.Routing.SubscribeRoutingSettingsChanged(Arg.Do<Action<Guid>>(c => pushed = c)).Returns(Substitute.For<IDisposable>());
        _ = this._session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [new(s_an, AgentAvailability.Available, true, 0)])));
        _ = this._session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[new(s_an, "An", "an@acme.test", MemberStatus.Active, false, [], 0, 1, 1)])));
        _ = this._session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [ChannelTestSupport.Account("Shop", ChannelAccountState.Active) with { ChannelAccountId = s_list }], true)));
        _ = this._session.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list, Agents = [new(s_an, 1, 0)] })),
                held.Task);
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Availability>(ParameterView.Empty).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "Availability_ReadyOnline").ConfigureAwait(true);

        await renderer.Dispatcher.InvokeAsync(() => pushed!(s_list)).ConfigureAwait(true);
        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        Assert.DoesNotContain("availability-partial", html, StringComparison.Ordinal);
        Assert.Contains("id=\"availability-ready\">1<", WebUnescape(html), StringComparison.Ordinal);

        held.SetException(new TimeoutException());
        _ = await UntilAsync(renderer, root, "availability-partial").ConfigureAwait(true);
    }

    [Fact]
    public async Task Availability_Failed_ShowsTheReason_NotAFigure()
    {
        _ = this._session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Forbidden, [])));
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Availability>(ParameterView.Empty).ConfigureAwait(true);

        string html = await UntilAsync(renderer, root, Failed).ConfigureAwait(true);

        Assert.Contains("Error_Forbidden", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("availability-ready", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Availability_Retry_TurnsTheErrorIntoLoading()
    {
        TaskCompletionSource<ListAgentAvailabilityOutcome> retry = new();
        _ = this._session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Unavailable, [])), retry.Task);

        await this.RetryShowsLoadingAsync<Availability>().ConfigureAwait(true);
    }

    [Fact]
    public async Task Settings_ChatRetry_TurnsTheErrorIntoLoading_AndKeepsTheUnsavedRules()
    {
        TaskCompletionSource<(OpStatus, bool)> retry = new();
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Unavailable, false)), retry.Task);
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new SignInRulesSnapshot(12, 7, 30, 0), 1));
        ComponentCapture components = new();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Settings>(ParameterView.Empty, components).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "sr-password").ConfigureAwait(true);
        SignInRulesScreen rules = (SignInRulesScreen)typeof(Settings)
            .GetField("_rules", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(components.Single<Settings>())!;
        rules.MinPasswordLength = 20;

        Task retried = await RetryAsync(renderer, components).ConfigureAwait(true);
        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain(Failed, html, StringComparison.Ordinal);

        retry.SetResult((OpStatus.Ok, true));
        await retried.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(20, rules.MinPasswordLength);
        _ = await this._session.Settings.Received(1).GetSignInRulesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SignInRules_Retry_TurnsTheErrorIntoLoading()
    {
        TaskCompletionSource<(OpStatus, SignInRulesSnapshot, int)> retry = new();
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, true));
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Unavailable, default(SignInRulesSnapshot), 0)), retry.Task);

        await this.RetryShowsLoadingAsync<Settings>().ConfigureAwait(true);
    }

    [Fact]
    public async Task Statistics_Retry_TurnsTheErrorIntoLoading()
    {
        TaskCompletionSource<CareReportOutcome> retry = new();
        this.AccountsAnswer();
        _ = this._session.CareReports
            .GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CareReportOutcome(OpStatus.Unavailable, null)), retry.Task);

        await this.RetryShowsLoadingAsync<Statistics>().ConfigureAwait(true);
    }

    [Fact]
    public async Task Statistics_NeverShowsOlderFigures_ForAnotherChoiceOrAfterAFailure()
    {
        TaskCompletionSource<CareReportOutcome> another = new();
        CareFiguresSnapshot figures = new(1, 2, 3, 4, 90_000, 7_200_000, 1, 2, 3);
        CareReportOutcome answer = new(OpStatus.Ok, new CareReportSnapshot(5, 2, 1, 0, figures, [], [], false));
        this.AccountsAnswer();
        _ = this._session.CareReports
            .GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(answer), another.Task, Task.FromResult(answer), Task.FromException<CareReportOutcome>(new TimeoutException()));
        ComponentCapture components = new();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Statistics>(ParameterView.Empty, components).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "stats-now").ConfigureAwait(true);
        CareReportScreen screen = (CareReportScreen)typeof(Statistics)
            .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(components.Single<Statistics>())!;

        Task chosen = await renderer.Dispatcher.InvokeAsync(() => Task.FromResult(screen.SetPeriodAsync(CarePeriodChoice.Month))).ConfigureAwait(true);
        string html = await UntilAsync(renderer, root, Loading).ConfigureAwait(true);
        Assert.DoesNotContain("stats-now", html, StringComparison.Ordinal);
        another.SetResult(answer);
        await chosen.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "stats-now").ConfigureAwait(true);

        await renderer.Dispatcher.InvokeAsync(() => screen.LoadAsync()).ConfigureAwait(true);
        await renderer.Dispatcher.InvokeAsync(() => screen.LoadAsync()).ConfigureAwait(true);
        html = await UntilAsync(renderer, root, Failed).ConfigureAwait(true);
        Assert.DoesNotContain("stats-now", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Statistics_ARangeThatIsNotOne_ShowsNoFigures_NotEvenALateAnswer()
    {
        TaskCompletionSource<CareReportOutcome> late = new();
        CareFiguresSnapshot figures = new(1, 2, 3, 4, 90_000, 7_200_000, 1, 2, 3);
        CareReportOutcome answer = new(OpStatus.Ok, new CareReportSnapshot(5, 2, 1, 0, figures, [], [], false));
        this.AccountsAnswer();
        _ = this._session.CareReports
            .GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(answer), late.Task);
        ComponentCapture components = new();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Statistics>(ParameterView.Empty, components).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "stats-now").ConfigureAwait(true);
        CareReportScreen screen = (CareReportScreen)typeof(Statistics)
            .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(components.Single<Statistics>())!;

        Task own = await renderer.Dispatcher.InvokeAsync(() => Task.FromResult(screen.SetPeriodAsync(CarePeriodChoice.Own))).ConfigureAwait(true);
        await renderer.Dispatcher.InvokeAsync(() => screen.SetOwnRangeAsync(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 19))).ConfigureAwait(true);
        late.SetResult(answer);
        await own.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await renderer.Dispatcher.InvokeAsync(() => screen.LoadAsync()).ConfigureAwait(true);
        string html = await UntilAsync(renderer, root, "Stats_RangeInvalid").ConfigureAwait(true);

        Assert.DoesNotContain("stats-now", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
        _ = await this._session.CareReports.Received(2)
            .GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
    }

    [Fact]
    public async Task Settings_ShowsLoadingInBothCards_ThenTheAnswers()
    {
        TaskCompletionSource<(OpStatus, bool)> chat = new();
        TaskCompletionSource<(OpStatus, SignInRulesSnapshot, int)> rules = new();
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns(chat.Task);
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>()).Returns(rules.Task);
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Settings>(ParameterView.Empty).ConfigureAwait(true);

        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        Assert.Equal(2, Count(html, Loading));
        Assert.DoesNotContain("settings-chat-receipts", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sr-password", html, StringComparison.Ordinal);

        chat.SetResult((OpStatus.Ok, false));
        rules.SetResult((OpStatus.Ok, new SignInRulesSnapshot(12, 7, 30, 0), 1));
        html = await UntilAsync(renderer, root, "sr-password").ConfigureAwait(true);

        Assert.Contains("settings-chat-receipts", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_Failed_ShowsTheReasonInBothCards_NotADefault()
    {
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, false));
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Unavailable, default(SignInRulesSnapshot), 0));
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Settings>(ParameterView.Empty).ConfigureAwait(true);

        string html = await UntilAsync(renderer, root, "Error_Unavailable").ConfigureAwait(true);

        Assert.Contains("Error_Forbidden", html, StringComparison.Ordinal);
        Assert.Equal(2, Count(html, Failed));
        Assert.DoesNotContain("settings-chat-receipts", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sr-password", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Statistics_ShowsLoading_ThenTheFigures()
    {
        TaskCompletionSource<CareReportOutcome> report = new();
        this.AccountsAnswer();
        this.ReportAnswers(report.Task);
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Statistics>(ParameterView.Empty).ConfigureAwait(true);

        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("stats-now", html, StringComparison.Ordinal);

        CareFiguresSnapshot figures = new(1, 2, 3, 4, 90_000, 7_200_000, 1, 2, 3);
        report.SetResult(new CareReportOutcome(OpStatus.Ok, new CareReportSnapshot(5, 2, 1, 0, figures, [], [], false)));
        html = await UntilAsync(renderer, root, "stats-now").ConfigureAwait(true);

        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Statistics_Failed_ShowsTheReason_NotFigures()
    {
        this.AccountsAnswer();
        this.ReportAnswers(Task.FromResult(new CareReportOutcome(OpStatus.Unavailable, null)));
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Statistics>(ParameterView.Empty).ConfigureAwait(true);

        string html = await UntilAsync(renderer, root, Failed).ConfigureAwait(true);

        Assert.Contains("Error_Unavailable", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("stats-now", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProxyPicker_ShowsLoading_NotNoProxy_ThenTheChoices_AndKeepsThemWhileReadingAgain()
    {
        TaskCompletionSource<ListEgressProxiesOutcome> first = new();
        TaskCompletionSource<ListEgressProxiesOutcome> second = new();
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(first.Task, second.Task);
        ProxyDirectory proxies = new(() => client);
        Task read = proxies.LoadAsync();

        string html = await this.PickerAsync(proxies).ConfigureAwait(true);
        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<select", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Channels_Proxy_None", html, StringComparison.Ordinal);

        first.SetResult(new ListEgressProxiesOutcome(
            OpStatus.Ok, [new(Guid.CreateVersion7(), "Office", EgressProxyKind.Http, "proxy.acme.test", 8080, false, 1, default, 0)], true));
        await read.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        html = await this.PickerAsync(proxies).ConfigureAwait(true);
        Assert.Contains("<select", html, StringComparison.Ordinal);
        Assert.Contains("Office", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);

        read = proxies.LoadAsync();
        html = await this.PickerAsync(proxies).ConfigureAwait(true);
        Assert.Contains("Office", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
        second.SetResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true));
        await read.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ProxyPicker_Failed_ShowsTheReason()
    {
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Unavailable, [], true)));
        ProxyDirectory proxies = new(() => client);
        await proxies.LoadAsync().ConfigureAwait(true);

        string html = await this.PickerAsync(proxies).ConfigureAwait(true);

        Assert.Contains("Error_Unavailable", html, StringComparison.Ordinal);
        Assert.Contains("State_Retry", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<select", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Loading, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProxyPicker_Retry_TurnsTheErrorIntoLoading()
    {
        TaskCompletionSource<ListEgressProxiesOutcome> retry = new();
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Unavailable, [], true)), retry.Task);
        ProxyDirectory proxies = new(() => client);
        await proxies.LoadAsync().ConfigureAwait(true);
        ComponentCapture components = new();
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton<IComponentActivator>(components);
        ServiceProvider provider = services.BuildServiceProvider();
        this._scopes.Add(provider);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        this._scopes.Add(renderer);
        HtmlRootComponent root = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<ProxyPicker>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ProxyPicker.Id)] = "proxy",
                [nameof(ProxyPicker.Proxies)] = proxies,
            }))).ConfigureAwait(true);

        Task retried = await RetryAsync(renderer, components).ConfigureAwait(true);
        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);

        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain(Failed, html, StringComparison.Ordinal);
        retry.SetResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true));
        await retried.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.Contains("<select", await HtmlAsync(renderer, root).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routing_SearchOffersOnlyMembersWhoAreNotInThePool()
    {
        _ = this._session.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(new GetRoutingSettingsOutcome(
            OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list, Mode = RoutingMode.RoundRobin, Agents = [new(s_an, 1, 0)] }));
        _ = this._session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [])));
        IReadOnlyList<OrganizationMemberSnapshot> members = [new(s_an, "An", "an@acme.test"), new(s_self, "Binh", "b@acme.test")];
        FakeDirectory.Serve(this._session.Members, members);
        _ = this._session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        ComponentCapture components = new();
        ServiceProvider provider = this.Services(admin, components);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        this._scopes.Add(renderer);
        ParameterView parameters = ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ChannelRouting.AccountIdText)] = s_list.ToString() });
        HtmlRootComponent root = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<ChannelRouting>(parameters))
            .ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "routing-pool").ConfigureAwait(true);
        RoutingScreen screen = (RoutingScreen)typeof(ChannelRouting)
            .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(components.Single<ChannelRouting>())!;

        await renderer.Dispatcher.InvokeAsync(() => screen.Search.OpenAsync()).ConfigureAwait(true);
        string html = await UntilAsync(renderer, root, "person-results").ConfigureAwait(true);

        string offered = html[html.IndexOf("person-results", StringComparison.Ordinal)..];
        offered = offered[..offered.IndexOf("</ul>", StringComparison.Ordinal)];
        Assert.Contains("Binh", offered, StringComparison.Ordinal);
        Assert.DoesNotContain(">An<", offered, StringComparison.Ordinal);
    }

    /// <summary>Presses the Retry button of the state box that failed, and returns without waiting for the answer.</summary>
    private static Task<Task> RetryAsync(HtmlRenderer renderer, ComponentCapture components)
        => renderer.Dispatcher.InvokeAsync(() => Task.FromResult(components.Failed().OnRetry.InvokeAsync()));

    private async Task RetryShowsLoadingAsync<TPage>()
        where TPage : IComponent
    {
        ComponentCapture components = new();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<TPage>(ParameterView.Empty, components).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, Failed).ConfigureAwait(true);

        _ = await RetryAsync(renderer, components).ConfigureAwait(true);
        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);

        Assert.Contains(Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain(Failed, html, StringComparison.Ordinal);
    }

    private static int Count(string html, string part) => html.Split(part).Length - 1;

    private static string WebUnescape(string html) => System.Net.WebUtility.HtmlDecode(html).Replace("\r", string.Empty, StringComparison.Ordinal);

    private static Task<string> HtmlAsync(HtmlRenderer renderer, HtmlRootComponent root)
        => renderer.Dispatcher.InvokeAsync(root.ToHtmlString);

    /// <summary>The page as soon as it holds <paramref name="part"/>: the screens go on away from the dispatcher.</summary>
    private static async Task<string> UntilAsync(HtmlRenderer renderer, HtmlRootComponent root, string part)
    {
        Stopwatch waited = Stopwatch.StartNew();
        string html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        while (!html.Contains(part, StringComparison.Ordinal) && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(10).ConfigureAwait(true);
            html = await HtmlAsync(renderer, root).ConfigureAwait(true);
        }

        Assert.Contains(part, html, StringComparison.Ordinal);
        return html;
    }

    [Theory]
    [InlineData(RoutingMode.Manual, "")]
    [InlineData(RoutingMode.SelfClaim, "routing-first-replier")]
    [InlineData(RoutingMode.RoundRobin, "routing-online routing-keep-returning routing-max-unreplied routing-pool routing-shuffle routing-apply-now routing-reset agent-weight")]
    [InlineData(RoutingMode.LoadBalanced, "routing-online routing-keep-returning routing-max-unreplied routing-pool")]
    public async Task Routing_ShowsOnlyWhatTheModeUses(RoutingMode mode, string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        _ = this._session.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(new GetRoutingSettingsOutcome(
            OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list, Mode = mode, Agents = [new(s_an, 1, 0)] }));
        ParameterView parameters = ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ChannelRouting.AccountIdText)] = s_list.ToString() });
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<ChannelRouting>(parameters).ConfigureAwait(true);

        string html = await UntilAsync(renderer, root, "routing-visibility").ConfigureAwait(true);

        string[] all = ["routing-first-replier", "routing-online", "routing-keep-returning", "routing-max-unreplied", "routing-pool",
            "routing-shuffle", "routing-apply-now", "routing-reset", "agent-weight"];
        Assert.Equal(all.Where(shown.Split(' ').Contains), all.Where(id => html.Contains('"' + id + '"', StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Settings_SavedInPart_KeepTheBarAndNameThePartThatFailed(bool nameFails)
    {
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, true));
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new SignInRulesSnapshot(12, 7, 30, 0), 1));
        _ = this._session.Settings.SetOrganizationNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(nameFails ? OpStatus.Forbidden : OpStatus.Ok);
        _ = this._session.Settings.SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(nameFails ? OpStatus.Ok : OpStatus.Forbidden);
        ComponentCapture components = new();
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Settings>(ParameterView.Empty, components).ConfigureAwait(true);
        _ = await UntilAsync(renderer, root, "sr-password").ConfigureAwait(true);
        Settings page = components.Single<Settings>();
        SignInRulesScreen rules = (SignInRulesScreen)Member(page, "_rules");
        rules.MinPasswordLength = 20;
        SetField(page, "_name", "Cửa hàng Hoa Sen");

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await Invoke(page, "SendAsync").ConfigureAwait(true);
            _ = typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        }).ConfigureAwait(true);
        string html = await UntilAsync(renderer, root, nameFails ? "settings-name-error" : "settings-rules-error").ConfigureAwait(true);

        Assert.Contains("settings-save-bar", html, StringComparison.Ordinal);
        Assert.DoesNotContain(nameFails ? "settings-rules-error" : "settings-name-error", html, StringComparison.Ordinal);
        _ = await this._session.Settings.Received(1).SetOrganizationNameAsync("Cửa hàng Hoa Sen", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._session.Settings.Received(1).SetSignInRulesAsync(Arg.Any<SignInRulesSnapshot>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        object service = this._lastProvider!.GetRequiredService(typeof(Settings).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        Assert.Empty((System.Collections.IEnumerable)Member(service, "Items"));
    }

    [Theory]
    [InlineData("*", true, true)]
    [InlineData(AdminPermissions.ChannelAccountManage, true, false)]
    [InlineData("*", false, false)]
    public async Task Settings_AsksBeforeLeaving_OnlyWhileSomethingCanStillBeSaved(string permission, bool signedIn, bool asks)
    {
        _ = this._session.Settings.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, true));
        _ = this._session.Settings.GetSignInRulesAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new SignInRulesSnapshot(12, 7, 30, 0), 1));
        this._permissions = [permission];
        AdminSession signed = await this.SignInAsync().ConfigureAwait(true);
        ComponentCapture components = new();
        ServiceProvider provider = this.Services(signed, components);
        DomRenderer renderer = new(provider, provider.GetRequiredService<IJSRuntime>());
        this._scopes.Add(renderer);
        // A renderer that runs what follows a render: only then does the page's NavigationLock register itself.
        await renderer.ShowAsync<Settings>().ConfigureAwait(true);
        Settings page = components.Single<Settings>();
        SetField(page, "_name", "Cửa hàng Hoa Sen");
        AdminSession admin = (AdminSession)Member(page, "Session");
        if (!signedIn)
        {
            await renderer.Dispatcher.InvokeAsync(() => admin.SignOutAsync()).ConfigureAwait(true);
        }

        // Through the page's NavigationLock. The substitute's confirm answers no, so a page that asks is not left.
        FixedNavigation navigation = (FixedNavigation)this._lastProvider!.GetRequiredService<NavigationManager>();
        Task<bool> Leaves() => renderer.Dispatcher.InvokeAsync(navigation.LeaveAsync);

        Assert.Equal(!asks, await Leaves().ConfigureAwait(true));
        if (asks)
        {
            // Each alone is enough to let go: a server that cannot be reached, with the rights still held,
            // and a right lost after the page opened.
            Set(admin, nameof(AdminSession.State), AdminState.Starting);
            Set(admin, nameof(AdminSession.IsOffline), true);
            Assert.True(await Leaves().ConfigureAwait(true));
            Set(admin, nameof(AdminSession.State), AdminState.SignedIn);
            Set(admin, nameof(AdminSession.IsOffline), false);
            Assert.False(await Leaves().ConfigureAwait(true));
            Set(admin, nameof(AdminSession.Permissions), PermissionSet.Empty);
            Assert.True(await Leaves().ConfigureAwait(true));
        }

    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Channels_WithOnePlatformTheButtonConnects_WithMoreItOpensAMenu(int platforms)
    {
        this.AccountsAnswer();
        this._platforms = [.. ChannelPresentationTable.All.Take(platforms)];
        (HtmlRenderer renderer, HtmlRootComponent root) = await this.RenderAsync<Channels>(ParameterView.Empty).ConfigureAwait(true);

        string html = await UntilAsync(renderer, root, "channels-add-").ConfigureAwait(true);

        Assert.Equal(platforms > 1, html.Contains("popovertarget=\"channels-add-menu\"", StringComparison.Ordinal));
        foreach (ChannelPresentation platform in this._platforms)
        {
            Assert.Contains("id=\"channels-add-" + platform.Kind + "\"", html, StringComparison.Ordinal);
        }
    }

    private static void Set(AdminSession session, string name, object value)
        => typeof(AdminSession).GetProperty(name)!.SetValue(session, value);

    private static object Member(object target, string name)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy;
        for (Type? type = target.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(name, Any) is { } field)
            {
                return field.GetValue(target)!;
            }

            if (type.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } property)
            {
                return property.GetValue(target)!;
            }
        }

        throw new MissingMemberException(target.GetType().Name, name);
    }

    private static void SetField(object target, string name, object? value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static Task Invoke(object target, string name)
    {
        Task task = (Task)target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null)!;
        return task;
    }

    private void AccountsAnswer()
        => this._session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], true)));

    private void ReportAnswers(Task<CareReportOutcome> answer)
        => this._session.CareReports
            .GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(answer);

    private async Task<string> PickerAsync(ProxyDirectory proxies)
    {
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        ServiceProvider provider = services.BuildServiceProvider();
        this._scopes.Add(provider);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        this._scopes.Add(renderer);
        ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ProxyPicker.Id)] = "proxy",
            [nameof(ProxyPicker.Proxies)] = proxies,
        });
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ProxyPicker>(parameters).ConfigureAwait(true)).ToHtmlString()).ConfigureAwait(true);
    }

    /// <summary>Renders a page without waiting for the answers it asks for.</summary>
    private async Task<(HtmlRenderer Renderer, HtmlRootComponent Root)> RenderAsync<TPage>(
        ParameterView parameters, IComponentActivator? activator = null)
        where TPage : IComponent
    {
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        ServiceProvider provider = this.Services(admin, activator);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        this._scopes.Add(renderer);
        HtmlRootComponent root = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<TPage>(parameters)).ConfigureAwait(true);
        return (renderer, root);
    }

    private ServiceProvider Services(AdminSession admin, IComponentActivator? activator = null)
    {
        Assembly portal = typeof(Settings).Assembly;
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton<TimeProvider>(this._time);
        _ = services.AddSingleton(Substitute.For<IJSRuntime>());
        _ = services.AddSingleton(Substitute.For<IFileTransfer>());
        _ = services.AddPortraits();
        _ = services.AddSingleton(new StorageOptions());
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        _ = services.AddSingleton(Substitute.For<INavigationInterception>());
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => null, admin.Can, () => admin.IsOrganizationAdmin, this._time));
        _ = services.AddSingleton(_ => new ChannelAccountsScreen(() => null, admin.Can, this._time) { Platforms = this._platforms });
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        if (activator is not null)
        {
            _ = services.AddSingleton(activator);
        }

        ServiceProvider provider = services.BuildServiceProvider();
        this._scopes.Add(provider);
        this._lastProvider = provider;
        return provider;
    }

    private async Task<AdminSession> SignInAsync()
    {
        _ = this._session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Owner", this._permissions)));
        this._factory.Enqueue(this._session);
        this._vault.Local = new VaultEntry("nxs_stored", "acme", s_self.ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this._time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._scopes.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return admin;
    }

    private sealed class ComponentCapture : IComponentActivator
    {
        private readonly List<IComponent> _made = [];

        public T Single<T>() => Assert.Single(this._made.OfType<T>());

        /// <summary>The newest state box that shows a failure, and so has the Retry button.</summary>
        public ListState Failed() => this._made.OfType<ListState>().Last(static s => s.ErrorKey is not null);

        public IComponent CreateInstance(Type componentType)
        {
            IComponent component = (IComponent)Activator.CreateInstance(componentType)!;
            this._made.Add(component);
            return component;
        }
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/");

        // Asks the registered handlers, as a followed link does; false when one of them keeps the page.
        public Task<bool> LeaveAsync() => this.NotifyLocationChangingAsync("https://admin.example.com/rooms", null, false).AsTask();

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
