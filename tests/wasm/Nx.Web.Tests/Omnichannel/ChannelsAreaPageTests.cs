// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

/// <summary>The redrawn pages of the channels area: what stands first, what a row says and where an error stands.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it renders.")]
public sealed class ChannelsAreaPageTests : CrmHarness
{
    private static readonly Guid s_account = Guid.CreateVersion7();

    private static readonly string[] s_manager =
        [AdminPermissions.ConversationRead, AdminPermissions.ConversationAssign, AdminPermissions.MemberRead, AdminPermissions.ChannelAccountManage];

    // Without the right to read members nobody counts as gone, so made-up ids are enough.
    private static readonly string[] s_shift =
        [AdminPermissions.ConversationRead, AdminPermissions.ChannelAccountManage];

    [Theory]
    [InlineData(AgentBlocker.None, true, false, DutyState.Ready)]
    [InlineData(AgentBlocker.None, false, false, DutyState.NotOnline)]
    [InlineData(AgentBlocker.Offline, false, false, DutyState.NotOnline)]
    [InlineData(AgentBlocker.Full, true, false, DutyState.Full)]
    [InlineData(AgentBlocker.Full, false, false, DutyState.Full)]
    [InlineData(AgentBlocker.None, true, true, DutyState.OnNoList)]
    [InlineData(AgentBlocker.None, false, true, DutyState.OnNoList)]
    [InlineData(AgentBlocker.Away, false, true, DutyState.Away)]
    [InlineData(AgentBlocker.Away, false, false, DutyState.Away)]
    [InlineData(AgentBlocker.Locked, false, true, DutyState.Locked)]
    [InlineData(AgentBlocker.Locked, true, false, DutyState.Locked)]
    [InlineData(AgentBlocker.Inactive, false, true, DutyState.Inactive)]
    [InlineData(AgentBlocker.Inactive, true, false, DutyState.Inactive)]
    public void ARow_HasTheOneStateThatDecides(AgentBlocker blocker, bool online, bool onNoList, DutyState expected)
        => Assert.Equal(
            expected,
            AvailabilityScreen.StateOf(new AvailabilityRow(Guid.NewGuid(), "An", AgentAvailability.Available, online, 0, blocker, onNoList)));

    [Fact]
    public async Task Duty_CountsAsReadyOnlyWhoIsOnline_AndFiltersByAFigure()
    {
        DomRenderer page = await this.ShowDutyAsync(
        [
            new(Guid.CreateVersion7(), AgentAvailability.Available, true, 0),
            new(Guid.CreateVersion7(), AgentAvailability.Available, false, 0),
            new(Guid.CreateVersion7(), AgentAvailability.Away, true, 0),
        ]).ConfigureAwait(true);

        Assert.Equal("1", (await page.ByIdAsync("availability-ready").ConfigureAwait(true)).Text);
        Assert.Equal(3, await CountAsync(page, static n => n.HasClass("agent-state")).ConfigureAwait(true));
        DomNode away = await page.FindAsync(static n => n.HasClass("duty-figure") && n.Text.Contains("Availability_Duty_Away", StringComparison.Ordinal)).ConfigureAwait(true)
            ?? throw new InvalidOperationException("no figure");
        await page.ClickAsync(away).ConfigureAwait(true);

        Assert.Equal(1, await CountAsync(page, static n => n.HasClass("agent-state")).ConfigureAwait(true));
    }

    [Fact]
    public async Task Duty_FiltersNobodyByWhoWasOnline_OnceTheReadingMayBeOld()
    {
        DomRenderer page = await this.ShowDutyAsync(
        [
            new(Guid.CreateVersion7(), AgentAvailability.Available, true, 0),
            new(Guid.CreateVersion7(), AgentAvailability.Available, false, 0),
        ]).ConfigureAwait(true);
        await page.ClickAsync(await page.FindAsync(static n => n.HasClass("duty-figure")).ConfigureAwait(true)
            ?? throw new InvalidOperationException("no figure")).ConfigureAwait(true);
        Assert.Equal(1, await CountAsync(page, static n => n.HasClass("agent-state")).ConfigureAwait(true));
        // The page makes its screen itself; the connection drop reaches it as the session would pass it on.
        Availability component = await page.ComponentAsync<Availability>().ConfigureAwait(true) ?? throw new InvalidOperationException("no page");
        AvailabilityScreen screen = (AvailabilityScreen)typeof(Availability).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!;

        await page.Dispatcher.InvokeAsync(() => screen.SetOffline(true)).ConfigureAwait(true);

        Assert.Equal(2, await CountAsync(page, static n => n.HasClass("agent-state")).ConfigureAwait(true));
        Assert.Null(screen.ActiveStateFilter);
    }

    [Fact]
    public async Task Duty_DrawsAHundredRowsAPage()
    {
        DomRenderer page = await this.ShowDutyAsync(
            [.. Enumerable.Range(0, 101).Select(static _ => new AgentAvailabilitySnapshot(Guid.CreateVersion7(), AgentAvailability.Available, true, 0))]).ConfigureAwait(true);

        Assert.Equal(100, await CountAsync(page, static n => n.HasClass("agent-state")).ConfigureAwait(true));
    }

    [Fact]
    public async Task Duty_ChangesSeveralAfterOneQuestion_AndSaysWhatFailed()
    {
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        DomRenderer page = await this.ShowDutyAsync(
        [
            new(first, AgentAvailability.Available, true, 0),
            new(second, AgentAvailability.Available, true, 0),
        ]).ConfigureAwait(true);
        _ = this.Session.Routing.SetAgentAvailabilityAsync(second, Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Forbidden));

        DomNode all = await page.ByIdAsync("availability-select-page").ConfigureAwait(true);
        await page.RaiseAsync(all, "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("availability-bulk-Away").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.Session.Routing.DidNotReceive().SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("availability-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await this.Session.Routing.Received(1).SetAgentAvailabilityAsync(first, AgentAvailability.Away, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Session.Routing.Received(1).SetAgentAvailabilityAsync(second, AgentAvailability.Away, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains("Availability_Bulk_Result", (await page.ByIdAsync("availability-bulk-result").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        // Who failed stays ticked, so that the same act can be tried again.
        _ = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-select") && n.Has("checked"));
    }

    [Fact]
    public async Task Sharing_OffersToSaveOnlyWhatChanged_AndAsksBeforeItIsLeft()
    {
        DomRenderer page = await this.ShowAsync<ChannelRouting>(
            s_manager,
            "channels/" + s_account.ToString("D") + "/routing",
            _ => this.Session.Routing.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new GetRoutingSettingsOutcome(
                OpStatus.Ok,
                new RoutingSettingsSnapshot { ChannelAccountId = s_account, Mode = RoutingMode.Manual, Agents = [] }))),
            new Dictionary<string, object?> { [nameof(ChannelRouting.AccountIdText)] = s_account.ToString() }).ConfigureAwait(true);
        _ = await page.ByIdAsync("routing-form").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "routing-save").ConfigureAwait(true));
        NavigationLock leaving = await page.ComponentAsync<NavigationLock>().ConfigureAwait(true) ?? throw new InvalidOperationException("no lock");
        Assert.False(leaving.ConfirmExternalNavigation);

        await page.RaiseAsync(await page.ByIdAsync("routing-mode-SelfClaim").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        _ = await page.ByIdAsync("routing-save").ConfigureAwait(true);
        leaving = await page.ComponentAsync<NavigationLock>().ConfigureAwait(true) ?? throw new InvalidOperationException("no lock");
        Assert.True(leaving.ConfirmExternalNavigation);
        await page.Dispatcher.InvokeAsync(() => leaving.OnBeforeInternalNavigation.InvokeAsync(
            new LocationChangingContext { TargetLocation = "https://admin.example.com/channels", CancellationToken = CancellationToken.None })).ConfigureAwait(true);
        _ = await page.ByIdAsync("routing-leave-confirm").ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("routing-discard").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "routing-save").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheShareOfAnAgent_IsExplained_ToWhoeverReachesItsField()
    {
        DomRenderer page = await this.ShowAsync<ChannelRouting>(
            s_manager,
            "channels/" + s_account.ToString("D") + "/routing",
            _ => this.Session.Routing.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new GetRoutingSettingsOutcome(
                OpStatus.Ok,
                new RoutingSettingsSnapshot { ChannelAccountId = s_account, Mode = RoutingMode.RoundRobin, Agents = [new(Guid.CreateVersion7(), 1, 0)] }))),
            new Dictionary<string, object?> { [nameof(ChannelRouting.AccountIdText)] = s_account.ToString() }).ConfigureAwait(true);
        _ = await page.ByIdAsync("routing-pool").ConfigureAwait(true);

        DomNode share = await page.FindAsync(static n => n.HasClass("agent-weight")).ConfigureAwait(true) ?? throw new InvalidOperationException("no field");

        Assert.Equal("routing-weight-help", share.Attribute("aria-describedby"));
        Assert.Contains("Routing_Pool_Weight_Help", (await page.ByIdAsync("routing-weight-help").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        // A wrong share is said first, and the explanation stays with the field.
        await page.RaiseAsync(share, "onchange", new ChangeEventArgs { Value = "0" }).ConfigureAwait(true);
        DomNode form = await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true) ?? throw new InvalidOperationException("no form");
        await page.RaiseAsync(form, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        DomNode wrong = await page.FindAsync(static n => n.HasClass("agent-weight")).ConfigureAwait(true) ?? throw new InvalidOperationException("no field");
        string[] said = wrong.Attribute("aria-describedby")!.Split(' ');
        Assert.Equal(2, said.Length);
        Assert.StartsWith("weight-", said[0], StringComparison.Ordinal);
        Assert.Equal("routing-weight-help", said[1]);
        Assert.Equal("true", wrong.Attribute("aria-invalid"));
    }

    [Fact]
    public async Task Accounts_PutTroubleFirst_OpenSharingByName_AndShowFiftyAPage()
    {
        List<ChannelAccountSnapshot> rows =
        [
            .. Enumerable.Range(0, 50).Select(static i => new ChannelAccountSnapshot(Guid.CreateVersion7(), ChannelKind.ZaloPersonal, $"Kênh {i:00}", ChannelAccountState.Active, string.Empty, 0)),
            new(s_account, ChannelKind.ZaloPersonal, "Zulu", ChannelAccountState.NeedsRelogin, string.Empty, 0),
        ];

        DomRenderer page = await this.ShowChannelsAsync(rows).ConfigureAwait(true);

        IReadOnlyList<DomNode> names = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("channel-open"))];
        Assert.Equal(50, names.Count);
        Assert.Equal("Zulu", names[0].Text.Trim());
        Assert.Equal("channels/" + s_account.ToString("D") + "/routing", names[0].Attribute("href"));
    }

    [Fact]
    public async Task ANewCodeForAKnownAccount_DoesNotAskWhichOne()
    {
        DomRenderer page = await this.ShowChannelsAsync([]).ConfigureAwait(true);
        ChannelAccountsScreen screen = this.Provider.GetRequiredService<ChannelAccountsScreen>();

        await page.Dispatcher.InvokeAsync(() => screen.TokenConnect.OpenUpdate(
            new ChannelAccountSnapshot(s_account, ChannelKind.FacebookPage, "Trang", ChannelAccountState.NeedsRelogin, string.Empty, 0))).ConfigureAwait(true);

        _ = await page.ByIdAsync("access-token-value").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "access-token-external-id").ConfigureAwait(true));
        _ = await page.ByIdAsync("access-token-name").ConfigureAwait(true);
    }

    [Fact]
    public async Task ATagWithoutAName_SaysSoUnderTheName()
    {
        DomRenderer page = await this.ShowAsync<Tags>(
            Lead, "tags", _ => this.Session.Tags.ListTagsAsync(default, default).ReturnsForAnyArgs(Task.FromResult(new ListTagsOutcome(OpStatus.Ok, [])))).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("tags-new").ConfigureAwait(true)).ConfigureAwait(true);

        DomNode form = await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true) ?? throw new InvalidOperationException("no form");
        await page.RaiseAsync(form, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        Assert.Equal("true", (await page.ByIdAsync("tag-name").ConfigureAwait(true)).Attribute("aria-invalid"));
        Assert.Equal("tag-name-error tag-name-help", (await page.ByIdAsync("tag-name").ConfigureAwait(true)).Attribute("aria-describedby"));
        Assert.Equal("Tags_Error_Name", (await page.ByIdAsync("tag-name-error").ConfigureAwait(true)).Text.Trim());
    }

    private static async Task<int> CountAsync(DomRenderer page, Func<DomNode, bool> match)
        => (await page.NodesAsync().ConfigureAwait(false)).Count(match);

    private Task<DomRenderer> ShowDutyAsync(IReadOnlyList<AgentAvailabilitySnapshot> agents)
        => this.ShowAsync<Availability>(s_shift, "availability", data =>
        {
            _ = this.Session.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [.. agents])));
            _ = this.Session.Routing.SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));
            _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], true)));
        });

    private Task<DomRenderer> ShowChannelsAsync(IReadOnlyList<ChannelAccountSnapshot> rows)
        => this.ShowAsync<Channels>(s_manager, "channels", _ => this.Session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [.. rows], true))));
}
