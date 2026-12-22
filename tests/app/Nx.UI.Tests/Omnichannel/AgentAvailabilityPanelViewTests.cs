// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Headless tests of <see cref="AgentAvailabilityPanelView"/>.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and headless windows hold no unmanaged resources.")]
public sealed class AgentAvailabilityPanelViewTests
{
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000c002");

    private static readonly string[] s_keys =
    [
        "AgentAvailabilityTitle",
        "AgentAvailabilityAvailable",
        "AgentAvailabilityAway",
        "AgentAvailabilityLocked",
        "AgentAvailabilityOffline",
        "AgentAvailabilityOnline",
        "AgentAvailabilityLockedByManager",
        "AgentAvailabilityForbidden",
        "AgentAvailabilityFailed",
        "AgentAvailabilityTeamTitle",
        "AgentAvailabilityUnreplied",
        "AgentAvailabilityUnknownMember",
    ];

    private sealed class FakeClient : IAgentAvailabilityClient
    {
        public List<AgentAvailabilityItem> Rows { get; } = [];

        public List<AgentAvailability> SetCalls { get; } = [];

        public Task<(OpStatus Status, IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default)
            => Task.FromResult<(OpStatus, IReadOnlyList<AgentAvailabilityItem>)>((OpStatus.Ok, [.. this.Rows]));

        public Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default)
        {
            this.SetCalls.Add(availability);
            return Task.FromResult(OpStatus.Ok);
        }

        public IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged) => new NoopSubscription();
    }

    private sealed class NoopSubscription : IDisposable
    {
        public void Dispose()
        {
        }
    }

    [Fact]
    public Task Panel_Hidden_WhenSessionHasNoClient()
        => RunAsync(withClient: false, [OmnichannelPermissions.Read], [], (_, view, _) =>
        {
            Assert.False(Border(view).IsVisible);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Panel_ShowsOwnStatusAndOffersTwoChoices()
        => RunAsync(true, [OmnichannelPermissions.Read], [Row(SessionHarness.Me, AgentAvailability.Available)], (vm, view, _) =>
        {
            Assert.True(Border(view).IsVisible);
            Assert.True(Named<TextBlock>(view, "OwnAvailableText").IsVisible);
            Assert.Equal(vm.L.AgentAvailabilityAvailable, Named<TextBlock>(view, "OwnAvailableText").Text);
            RadioButton available = Named<RadioButton>(view, "AvailableChoice");
            RadioButton away = Named<RadioButton>(view, "AwayChoice");
            Assert.True(available.IsChecked);
            Assert.False(away.IsChecked);
            Assert.True(available.IsEnabled);
            Assert.True(away.IsEnabled);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Panel_Locked_DisablesChoicesAndShowsLockedText()
        => RunAsync(true, [OmnichannelPermissions.Read], [Row(SessionHarness.Me, AgentAvailability.Locked)], (vm, view, _) =>
        {
            Assert.False(Named<RadioButton>(view, "AvailableChoice").IsEnabled);
            Assert.False(Named<RadioButton>(view, "AwayChoice").IsEnabled);
            TextBlock locked = Named<TextBlock>(view, "LockedByManagerText");
            Assert.True(locked.IsVisible);
            Assert.Equal("Quản lý đã khóa nhận khách. Liên hệ quản lý để mở lại.", locked.Text);
            vm.L.Locale = AppLocale.English;
            Assert.Equal("A manager locked your receiving status. Ask a manager to unlock it.", vm.L.AgentAvailabilityLockedByManager);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Panel_ClickAway_CallsClientOnceWithAway()
        => RunAsync(true, [OmnichannelPermissions.Read], [Row(SessionHarness.Me, AgentAvailability.Available)], async (vm, view, client) =>
        {
            RadioButton away = Named<RadioButton>(view, "AwayChoice");
            Click(away);
            await Task.Yield();
            Pump();
            Assert.Equal([AgentAvailability.Away], client.SetCalls);
            Assert.True(vm.AgentStatus.IsOwnAway);
            Assert.True(away.IsChecked);
            Assert.False(Named<RadioButton>(view, "AvailableChoice").IsChecked);
        });

    [Fact]
    public Task Panel_ClickSelectedChoice_StaysCheckedAndDoesNotCallClient()
        => RunAsync(true, [OmnichannelPermissions.Read], [Row(SessionHarness.Me, AgentAvailability.Available)], async (vm, view, client) =>
        {
            RadioButton available = Named<RadioButton>(view, "AvailableChoice");
            Click(available);
            Click(available);
            await Task.Yield();
            Pump();
            Assert.True(available.IsChecked);
            Assert.False(Named<RadioButton>(view, "AwayChoice").IsChecked);
            Assert.True(vm.AgentStatus.IsOwnAvailable);
            Assert.Empty(client.SetCalls);
        });

    [Fact]
    public Task Panel_FailureLines_ShowOnlyTheMatchingText()
        => RunAsync(true, [OmnichannelPermissions.Read], [Row(SessionHarness.Me, AgentAvailability.Available)], (vm, view, _) =>
        {
            TextBlock forbidden = Named<TextBlock>(view, "ForbiddenText");
            TextBlock failed = Named<TextBlock>(view, "FailedText");
            Assert.False(forbidden.IsVisible);
            Assert.False(failed.IsVisible);

            vm.AgentStatus.LastFailure = AgentAvailabilityFailure.Forbidden;
            Pump();
            Assert.True(forbidden.IsVisible);
            Assert.False(failed.IsVisible);
            Assert.Equal(vm.L.AgentAvailabilityForbidden, forbidden.Text);

            vm.AgentStatus.LastFailure = AgentAvailabilityFailure.Failed;
            Pump();
            Assert.False(forbidden.IsVisible);
            Assert.True(failed.IsVisible);
            Assert.Equal(vm.L.AgentAvailabilityFailed, failed.Text);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Panel_OfflineRow_ShowsOfflineTextAndHasNoOfflineControl()
        => RunAsync(
            true,
            [OmnichannelPermissions.Read, OmnichannelPermissions.Assign],
            [Row(SessionHarness.Me, AgentAvailability.Available), Row(s_lan, AgentAvailability.Away, online: false)],
            (vm, view, _) =>
            {
                ItemsControl list = Named<ItemsControl>(view, "TeamList");
                List<TextBlock> offline = [.. list.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Text == vm.L.AgentAvailabilityOffline && t.IsEffectivelyVisible)];
                TextBlock offlineText = Assert.Single(offline);
                Assert.True(offlineText.IsEffectivelyVisible);
                List<RadioButton> choices = [.. view.GetLogicalDescendants().OfType<RadioButton>()];
                Assert.Equal(2, choices.Count);
                Assert.DoesNotContain(choices, c => Equals(c.Content, vm.L.AgentAvailabilityOffline));
                Assert.DoesNotContain(view.GetLogicalDescendants().OfType<Button>(), b => b is not RadioButton);
                return Task.CompletedTask;
            });

    [Fact]
    public Task ConversationList_HostsPanelOnlyInOmnichannel_AndKeepsRowOrder()
        => RunAsync(
            true,
            [OmnichannelPermissions.Read],
            [Row(SessionHarness.Me, AgentAvailability.Available)],
            (vm, view, _) =>
            {
                ConversationListView list = new() { DataContext = vm };
                Window window = HeadlessWindows.Track(new Window { Width = 360, Height = 700, Content = list });
                window.Show();
                try
                {
                    vm.Navigation.ActiveSection = WorkspaceSection.InternalChat;
                    Pump();
                    AgentAvailabilityPanelView panel = list.GetLogicalDescendants().OfType<AgentAvailabilityPanelView>().Single();
                    Assert.False(panel.IsVisible);

                    vm.Navigation.ActiveSection = WorkspaceSection.Omnichannel;
                    Pump();
                    Assert.True(panel.IsVisible);

                    Grid grid = Assert.IsType<Grid>(panel.GetLogicalParent());
                    Border notice = grid.Children.OfType<Border>().Single();
                    Button strangers = grid.Children.OfType<Button>().Single(b => b.Name == "StrangersSummaryRow");
                    ListBox conversations = grid.Children.OfType<ListBox>().Single(b => b.Name == "ConversationsListBox");
                    Assert.Equal(4, grid.RowDefinitions.Count);
                    Assert.Equal(0, Grid.GetRow(panel));
                    Assert.Equal(1, Grid.GetRow(notice));
                    Assert.Equal(2, Grid.GetRow(strangers));
                    Assert.Equal(3, Grid.GetRow(conversations));

                    vm.Navigation.ActiveSection = WorkspaceSection.InternalChat;
                    Pump();
                    Assert.False(panel.IsVisible);
                }
                finally
                {
                    window.Close();
                }

                return Task.CompletedTask;
            });

    [Fact]
    public Task Panel_TeamHidden_WithoutAssignPermission()
        => RunAsync(
            true,
            [OmnichannelPermissions.Read],
            [Row(SessionHarness.Me, AgentAvailability.Available), Row(s_lan, AgentAvailability.Away)],
            (vm, view, _) =>
            {
                Assert.False(Named<StackPanel>(view, "TeamBlock").IsVisible);
                Assert.Empty(vm.AgentStatus.Team);
                Assert.Equal(0, Named<ItemsControl>(view, "TeamList").ItemCount);
                return Task.CompletedTask;
            });

    [Fact]
    public Task Panel_TeamShown_ForAssignHolder_WithRowsAndCounts()
        => RunAsync(
            true,
            [OmnichannelPermissions.Read, OmnichannelPermissions.Assign],
            [
                Row(SessionHarness.Me, AgentAvailability.Available),
                Row(s_lan, AgentAvailability.Away, online: false, unreplied: 3),
                Row(s_minh, AgentAvailability.Locked),
            ],
            (vm, view, _) =>
            {
                Assert.True(Named<StackPanel>(view, "TeamBlock").IsVisible);
                Assert.Equal(3, vm.AgentStatus.Team.Count);
                Assert.Equal(3, Named<ItemsControl>(view, "TeamList").ItemCount);
                Assert.Equal(vm.AgentStatus.AvailableCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Named<TextBlock>(view, "AvailableCountText").Text);
                Assert.Equal(vm.AgentStatus.AwayCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Named<TextBlock>(view, "AwayCountText").Text);
                Assert.Equal(vm.AgentStatus.LockedCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Named<TextBlock>(view, "LockedCountText").Text);
                List<TextBlock> unrepliedLabels = [.. Named<ItemsControl>(view, "TeamList").GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Text == vm.L.AgentAvailabilityUnreplied)];
                Assert.Equal(3, unrepliedLabels.Count);
                TextBlock visibleLabel = Assert.Single(unrepliedLabels, t => t.IsEffectivelyVisible);
                Assert.NotNull(visibleLabel);
                Assert.Equal(1, vm.AgentStatus.AvailableCount);
                Assert.Equal(1, vm.AgentStatus.AwayCount);
                Assert.Equal(1, vm.AgentStatus.LockedCount);
                return Task.CompletedTask;
            });

    [Fact]
    public void Panel_Strings_ResolveInBothCultures()
    {
        LocalizationService loc = new();
        foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
        {
            loc.Locale = locale;
            foreach (string key in s_keys)
            {
                string value = loc.Get(key);
                Assert.False(string.IsNullOrWhiteSpace(value), key);
                Assert.NotEqual(key, value);
            }
        }
    }

    private static AgentAvailabilityItem Row(Guid id, AgentAvailability a, bool online = true, int unreplied = 0) => new(id, a, online, unreplied);

    private static Border Border(AgentAvailabilityPanelView view) => Named<Border>(view, "PanelBorder");

    private static T Named<T>(AgentAvailabilityPanelView view, string name)
        where T : Control
        => view.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    private static void Click(Control control)
    {
        Window window = Assert.IsType<Window>(TopLevel.GetTopLevel(control));
        Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Pump();
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(
        bool withClient,
        string[] permissions,
        AgentAvailabilityItem[] rows,
        Func<WorkspaceViewModel, AgentAvailabilityPanelView, FakeClient, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeClient client = new();
                client.Rows.AddRange(rows);
                IWorkspaceSession ws = Substitute.For<IWorkspaceSession>();
                OmnichannelPermissionSet set = OmnichannelPermissionSet.Create(permissions);
                _ = ws.Account.Returns(SessionHarness.NewAccount());
                _ = ws.OmnichannelPermissions.Returns(set);
                _ = ws.AgentAvailabilityClient.Returns(withClient ? client : null);
                List<ConversationMemberItem> directory =
                [
                    new() { MemberId = SessionHarness.Me, DisplayName = "Tôi" },
                    new() { MemberId = s_lan, DisplayName = "Lan" },
                    new() { MemberId = s_minh, DisplayName = "Minh" },
                ];
                _ = ws.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(directory));

                WorkspaceViewModel vm = new(ws, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService());
                await using (vm.ConfigureAwait(true))
                {
                    AgentAvailabilityPanelView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 360, Height = 600, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        await Task.Yield();
                        Pump();
                        await body(vm, view, client).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
