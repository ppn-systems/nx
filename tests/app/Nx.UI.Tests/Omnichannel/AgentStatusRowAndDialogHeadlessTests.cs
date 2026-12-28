// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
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
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The receive status row of the customer list and its dialog, through the real shell, workspace and list.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and headless windows hold no unmanaged resources.")]
public sealed class AgentStatusRowAndDialogHeadlessTests
{
    private const int Phone = 360;
    // Still the narrow layout, and wider than the dialog of a wide one.
    private const int Narrow = 600;
    private const int Wide = 1320;

    // The member of EmptyListSession.
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-000000000002");
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000c002");

    private static readonly Guid s_nameless = Guid.Parse("01930000-0000-7000-8000-00000000c009");

    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly string[] s_supervise = [OmnichannelPermissions.Read, OmnichannelPermissions.Assign];

    private static readonly string[] s_keys =
    [
        "AgentAvailabilityTitle",
        "AgentAvailabilityAvailable",
        "AgentAvailabilityAway",
        "AgentAvailabilityLocked",
        "AgentAvailabilityOffline",
        "AgentAvailabilityLockedByManager",
        "AgentAvailabilityForbidden",
        "AgentAvailabilityFailed",
        "AgentAvailabilityTeamTitle",
        "AgentAvailabilityTeamSummary",
        "AgentAvailabilityUnreplied",
        "AgentAvailabilityUnknownMember",
    ];

    private sealed class FakeClient : IAgentAvailabilityClient
    {
        public List<AgentAvailabilityItem> Rows { get; } = [];

        public List<AgentAvailability> SetCalls { get; } = [];

        public OpStatus SetStatus { get; set; } = OpStatus.Ok;

        public int Lists { get; private set; }

        public Action<AgentAvailabilityItem>? Push { get; private set; }

        public Task<(OpStatus Status, IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default)
        {
            this.Lists++;
            return Task.FromResult<(OpStatus, IReadOnlyList<AgentAvailabilityItem>)>((OpStatus.Ok, [.. this.Rows]));
        }

        public Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default)
        {
            this.SetCalls.Add(availability);
            return Task.FromResult(this.SetStatus);
        }

        public IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged)
        {
            this.Push = onChanged;
            return new NoopSubscription();
        }
    }

    private sealed class NoopSubscription : IDisposable
    {
        public void Dispose()
        {
        }
    }

    [Fact]
    public Task TheCustomerList_BeginsWithOneRow_AndOnlyThere()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            Assert.False(scene.StatusRow.IsEffectivelyVisible);

            scene.SwitchTo(WorkspaceSection.Omnichannel);
            Button row = scene.StatusRow;
            Assert.True(row.IsEffectivelyVisible);
            ListBox conversations = scene.Named<ListBox>("ConversationsListBox");
            Assert.True(scene.Top(row) < scene.Top(conversations));
            // Nothing but the row stands above the customers.
            Assert.Equal(scene.Top(conversations), scene.Top(row) + row.Bounds.Height, 0.5);
            Assert.False(scene.IsDialogShown);
            Assert.DoesNotContain(
                scene.List.GetVisualDescendants().OfType<RadioButton>(),
                static choice => choice.IsEffectivelyVisible);

            scene.SwitchTo(WorkspaceSection.InternalChat);
            Assert.False(row.IsEffectivelyVisible);
        });

    [Fact]
    public Task WithoutThePermission_NoRow_AndNothingIsLoaded()
        => RunAsync(Wide, [], [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            Assert.False(scene.StatusRow.IsEffectivelyVisible);
            Assert.Equal(0, scene.Client.Lists);

            // The permission that comes later shows the row, loaded once: the start was made while it was hidden.
            scene.Grant(s_read);
            Assert.True(scene.StatusRow.IsEffectivelyVisible);
            Assert.Equal(1, scene.Client.Lists);
        });

    [Fact]
    public Task TheAccountGivenToTheListOnScreen_IsStartedOnce()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Away)], scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            scene.SwitchTo(WorkspaceSection.InternalChat);
            scene.SwitchTo(WorkspaceSection.Omnichannel);

            Assert.Equal(1, scene.Client.Lists);
            Assert.Equal(scene.Vm.L.AgentAvailabilityAway, scene.Named<TextBlock>("OwnStatus").Text);
        });

    [Fact]
    public Task TheRow_HidesForASearchAndTheStrangers_AndStaysForAFilterAndAnEmptyList()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);

            // The substitute session has no customers: the list is empty.
            Assert.Empty(scene.Vm.ConversationList.Conversations);
            Assert.True(scene.StatusRow.IsEffectivelyVisible);

            foreach (Nx.UI.ViewModels.Workspace.Conversations.FilterTabItemViewModel tab in scene.Vm.ConversationList.FilterTabs)
            {
                tab.SelectCommand.Execute(null);
                scene.Pump();
                Assert.True(scene.StatusRow.IsEffectivelyVisible);
            }

            scene.Vm.ConversationList.SearchQuery = "a";
            scene.Pump();
            Assert.False(scene.StatusRow.IsEffectivelyVisible);
            scene.Vm.ConversationList.SearchQuery = string.Empty;
            scene.Pump();
            Assert.True(scene.StatusRow.IsEffectivelyVisible);

            scene.Vm.ConversationList.IsStrangersFilterActive = true;
            scene.Pump();
            Assert.False(scene.StatusRow.IsEffectivelyVisible);
        });

    [Fact]
    public Task APush_ChangesTheRowsWordDotAndCount_WithNothingOpened()
        => RunAsync(
            Wide,
            s_supervise,
            [Row(s_me, AgentAvailability.Available), Row(s_lan, AgentAvailability.Available), Row(s_minh, AgentAvailability.Away)],
            scene =>
            {
                scene.SwitchTo(WorkspaceSection.Omnichannel);
                TextBlock status = scene.Named<TextBlock>("OwnStatus");
                TextBlock summary = scene.Named<TextBlock>("TeamSummary");
                Assert.Equal("Sẵn sàng", status.Text);
                Assert.Equal("2/3 sẵn sàng", summary.Text);
                Assert.Equal("2/3 sẵn sàng", Description(scene.StatusRow));
                TextBlock title = scene.Named<TextBlock>("RowTitle");
                title.Measure(Size.Infinity);
                Assert.True(title.DesiredSize.Width <= title.Bounds.Width + 0.5, "the title is cut");
                Assert.True(summary.IsEffectivelyVisible);
                Assert.True(summary.Bounds.Width > 0);
                Assert.True(scene.Named<Ellipse>("AvailableDot").IsEffectivelyVisible);
                Assert.Equal(scene.Brush("Nx.TextMuted"), ColorOf(status.Foreground));

                scene.Client.Push!(Row(s_me, AgentAvailability.Away));
                scene.Pump();

                Assert.Equal("Tạm vắng", status.Text);
                Assert.Equal("1/3 sẵn sàng", summary.Text);
                Assert.Equal("1/3 sẵn sàng", Description(scene.StatusRow));
                Assert.False(scene.Named<Ellipse>("AvailableDot").IsEffectivelyVisible);
                Assert.True(scene.Named<Ellipse>("AwayDot").IsEffectivelyVisible);
                Assert.Equal(scene.Brush("Nx.Warning"), ColorOf(status.Foreground));
                Assert.Equal("Trạng thái nhận khách: Tạm vắng", AutomationProperties.GetName(scene.StatusRow));

                scene.Client.Push!(Row(s_me, AgentAvailability.Locked));
                scene.Pump();
                Assert.Equal("Bị khóa", status.Text);
                Assert.True(scene.Named<Ellipse>("LockedDot").IsEffectivelyVisible);
                Assert.Equal(scene.Brush("Nx.Danger"), ColorOf(status.Foreground));
                Assert.False(scene.IsDialogShown);

                scene.Vm.L.Locale = AppLocale.English;
                scene.Pump();
                Assert.Equal("Locked", status.Text);
                Assert.Equal("1/3 available", summary.Text);
                Assert.Equal("1/3 available", Description(scene.StatusRow));
                Assert.Equal("Receiving status: Locked", AutomationProperties.GetName(scene.StatusRow));
            });

    [Fact]
    public Task WithoutTheAssignPermission_NoCountAndNoTeam()
        => RunAsync(
            Wide,
            s_read,
            [Row(s_me, AgentAvailability.Available), Row(s_lan, AgentAvailability.Away)],
            scene =>
            {
                scene.OpenByMouse();
                Assert.True(string.IsNullOrEmpty(scene.Named<TextBlock>("TeamSummary").Text));
                Assert.True(string.IsNullOrEmpty(Description(scene.StatusRow)));
                Assert.False(scene.Named<Grid>("TeamBlock").IsEffectivelyVisible);
                Assert.Empty(scene.Vm.AgentStatus.Team);
            });

    [Theory]
    [InlineData("mouse", "escape")]
    [InlineData("mouse", "back")]
    [InlineData("mouse", "button")]
    [InlineData("mouse", "outside")]
    [InlineData("touch", "escape")]
    [InlineData("touch", "back")]
    [InlineData("touch", "button")]
    [InlineData("touch", "outside")]
    [InlineData("enter", "escape")]
    [InlineData("space", "button")]
    public Task TheRow_OpensTheDialog_WhichClosesAndGivesTheFocusBack(string open, string close)
        => RunAsync(Phone, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            switch (open)
            {
                case "mouse":
                    scene.Click(scene.Center(scene.StatusRow));
                    break;
                case "touch":
                    scene.Touch(scene.Center(scene.StatusRow));
                    break;
                case "enter":
                    _ = scene.StatusRow.Focus(NavigationMethod.Tab);
                    scene.Key(PhysicalKey.Enter);
                    break;
                default:
                    _ = scene.StatusRow.Focus(NavigationMethod.Tab);
                    scene.Key(PhysicalKey.Space);
                    break;
            }

            Assert.True(scene.Dialog.IsEffectivelyVisible, "did not open");
            Assert.False(scene.StatusRow.IsFocused);

            switch (close)
            {
                case "escape":
                    scene.Key(PhysicalKey.Escape);
                    break;
                case "back":
                    Assert.True(scene.Back());
                    break;
                case "button":
                    scene.Click(scene.Center(scene.Named<Button>("AgentStatusCloseButton")));
                    break;
                default:
                    scene.Click(new Point(5, 5));
                    break;
            }

            Assert.False(scene.Dialog.IsEffectivelyVisible, "still open");
            Assert.False(scene.Vm.AgentStatus.IsDialogOpen);
            Assert.True(scene.StatusRow.IsFocused, "the focus did not return to the row");
        });

    [Fact]
    public Task APressInsideTheDialog_DoesNotCloseIt()
        => RunAsync(Phone, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.OpenByMouse();
            Border card = scene.Named<Border>("Card");
            scene.Click(card.TranslatePoint(new Point(4, 4), scene.Window)!.Value);
            Assert.True(scene.Dialog.IsEffectivelyVisible);
        });

    [Fact]
    public Task LosingThePermission_ClosesTheDialogAndTakesTheRow()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.OpenByMouse();

            scene.Grant([]);

            Assert.False(scene.Vm.AgentStatus.IsDialogOpen);
            Assert.False(scene.Dialog.IsEffectivelyVisible);
            Assert.False(scene.StatusRow.IsEffectivelyVisible);

            // It does not come back by itself with the permission.
            scene.Grant(s_read);
            Assert.False(scene.Dialog.IsEffectivelyVisible);
        });

    [Fact]
    public Task AChoiceInTheDialog_CallsTheServerOnce_AndChangesTheRow()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.OpenByMouse();
            RadioButton available = scene.Named<RadioButton>("AvailableChoice");
            RadioButton away = scene.Named<RadioButton>("AwayChoice");
            Assert.True(available.IsChecked);
            Assert.False(away.IsChecked);

            scene.Click(scene.Center(available));
            Assert.True(available.IsChecked);
            Assert.Empty(scene.Client.SetCalls);

            scene.Click(scene.Center(away));

            Assert.Equal([AgentAvailability.Away], scene.Client.SetCalls);
            Assert.True(away.IsChecked);
            Assert.False(available.IsChecked);
            Assert.Equal(scene.Vm.L.AgentAvailabilityAway, scene.Named<TextBlock>("OwnStatus").Text);
            Assert.True(scene.Named<Ellipse>("AwayDot").IsVisible);
            Assert.True(scene.Dialog.IsEffectivelyVisible);

            // And back again.
            scene.Click(scene.Center(available));
            Assert.Equal([AgentAvailability.Away, AgentAvailability.Available], scene.Client.SetCalls);
            Assert.Equal(scene.Vm.L.AgentAvailabilityAvailable, scene.Named<TextBlock>("OwnStatus").Text);
        });

    [Theory]
    [InlineData(OpStatus.Forbidden, "ForbiddenText", "FailedText")]
    [InlineData(OpStatus.NotFound, "FailedText", "ForbiddenText")]
    public Task AFailedChange_StaysReadable_AndTheNextTryClearsIt(OpStatus answer, string shown, string other)
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Available)], scene =>
        {
            scene.OpenByMouse();
            scene.Client.SetStatus = answer;

            scene.Click(scene.Center(scene.Named<RadioButton>("AwayChoice")));

            Assert.True(scene.Named<TextBlock>(shown).IsEffectivelyVisible);
            Assert.False(scene.Named<TextBlock>(other).IsEffectivelyVisible);
            Assert.Equal(scene.Vm.L.AgentAvailabilityAvailable, scene.Named<TextBlock>("OwnStatus").Text);

            // Closed and opened again, it is still to be read.
            scene.Key(PhysicalKey.Escape);
            scene.OpenByMouse();
            Assert.True(scene.Named<TextBlock>(shown).IsEffectivelyVisible);

            scene.Client.SetStatus = OpStatus.Ok;
            scene.Click(scene.Center(scene.Named<RadioButton>("AwayChoice")));
            Assert.False(scene.Named<TextBlock>(shown).IsEffectivelyVisible);
        });

    [Fact]
    public Task ALock_DisablesTheChoices_AndSaysWhoLocked()
        => RunAsync(Wide, s_read, [Row(s_me, AgentAvailability.Locked)], scene =>
        {
            scene.OpenByMouse();
            Assert.False(scene.Named<RadioButton>("AvailableChoice").IsEnabled);
            Assert.False(scene.Named<RadioButton>("AwayChoice").IsEnabled);
            TextBlock locked = scene.Named<TextBlock>("LockedByManagerText");
            Assert.True(locked.IsEffectivelyVisible);
            Assert.Equal("Quản lý đã khóa nhận khách. Liên hệ quản lý để mở lại.", locked.Text);
        });

    [Theory]
    [InlineData(Phone)]
    [InlineData(Narrow)]
    [InlineData(Wide)]
    public Task ThirtyMembers_FitTheWindow_TheTeamScrolls_AndALongNameGivesWay(int width)
    {
        List<AgentAvailabilityItem> rows = [Row(s_me, AgentAvailability.Available)];
        for (int i = 0; i < 29; i++)
        {
            // Every status word, with and without "offline" and a count, so that the columns have something to line up.
            AgentAvailability status = (i % 3) switch { 0 => AgentAvailability.Available, 1 => AgentAvailability.Away, _ => AgentAvailability.Locked };
            rows.Add(Row(Member(i), status, online: i % 2 == 0, unreplied: (i % 5) switch { 0 => 0, 1 => 3, _ => 12 }));
        }

        return RunAsync(width, s_supervise, [.. rows], scene =>
        {
            scene.OpenByMouse();
            Border card = scene.Named<Border>("Card");
            Point at = card.TranslatePoint(default, scene.Window)!.Value;
            Assert.True(at.Y >= 0 && at.Y + card.Bounds.Height <= scene.Window.ClientSize.Height);
            Assert.True(at.X >= 0 && at.X + card.Bounds.Width <= width);
            if (width != Wide)
            {
                Assert.Equal(width, card.Bounds.Width, 0.5);
            }
            else
            {
                Assert.Equal(420, card.Bounds.Width, 0.5);
            }

            ScrollViewer scroll = scene.Named<ScrollViewer>("TeamScroll");
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height, "the team does not scroll");
            Assert.True(scroll.Viewport.Height > 100);

            ItemsControl team = scene.Named<ItemsControl>("TeamList");
            Assert.Equal(30, team.ItemCount);
            Grid[] lines = [.. team.GetRealizedContainers().Select(static c => c.GetVisualDescendants().OfType<Grid>().First())];
            AssertColumn(lines, "member-status", static text => 0);
            AssertColumn(lines, "member-offline", static text => 0);
            AssertColumn(lines, "member-unreplied-label", static text => 0);
            // The numbers are set to the right: they end together, and so does a line without one.
            AssertColumn(lines, "member-unreplied", static text => text.DesiredSize.Width);
            foreach (Grid line in lines)
            {
                TextBlock name = line.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Classes.Contains("member-name") && t.IsVisible);
                TextBlock status = line.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Classes.Contains("member-status") && t.IsVisible);
                Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
                status.Measure(Size.Infinity);
                Assert.True(status.Bounds.Width >= status.DesiredSize.Width - 0.5 && status.DesiredSize.Width > 0, "the status word is cut");
                Assert.True(status.TranslatePoint(new Point(status.Bounds.Width, 0), line)!.Value.X <= line.Bounds.Width + 0.5, "the status word is pushed out");
                // A short name is whole; a long one keeps room enough to be told apart.
                Assert.True(name.Text!.Length <= 3 || name.Bounds.Width > 60, $"no room for {name.Text}");
                // The scroll bar, drawn over the right edge, covers nothing of the line.
                Assert.True(line.TranslatePoint(new Point(line.Bounds.Width, 0), scroll)!.Value.X <= scroll.Bounds.Width - 12);

                // One line: name and status word share it.
                double nameMiddle = name.TranslatePoint(new Point(0, name.Bounds.Height / 2), line)!.Value.Y;
                double statusMiddle = status.TranslatePoint(new Point(0, status.Bounds.Height / 2), line)!.Value.Y;
                Assert.Equal(nameMiddle, statusMiddle, 2.0);
            }
        });
    }

    [Fact]
    public Task ATeamLine_MarksTheOwnOne_AndSaysOfflineAndUnrepliedOnlyWhenTheyAre()
        => RunAsync(
            Wide,
            s_supervise,
            [Row(s_me, AgentAvailability.Available), Row(s_lan, AgentAvailability.Away, online: false, unreplied: 3), Row(s_nameless, AgentAvailability.Locked)],
            scene =>
            {
                scene.OpenByMouse();
                string[] lines =
                [
                    .. scene.Named<ItemsControl>("TeamList").GetRealizedContainers().Select(static c => string.Join(
                        '|',
                        c.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text))),
                ];

                // The own mark follows the name, and not the far end of its column.
                TextBlock mark = scene.Window.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Classes.Contains("self-mark") && t.IsEffectivelyVisible);
                TextBlock own = mark.GetVisualParent()!.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Classes.Contains("member-name") && t.IsVisible);
                Assert.Equal(6, mark.TranslatePoint(default, scene.Window)!.Value.X - own.TranslatePoint(new Point(own.DesiredSize.Width, 0), scene.Window)!.Value.X, 1.0);

                Assert.Equal(["Bạn|Tôi|Sẵn sàng", "Lan|Tạm vắng|Ngoại tuyến|Chưa trả lời|3", "Thành viên không rõ tên|Bị khóa"], lines);
                Assert.Equal("1", scene.Named<TextBlock>("AvailableCountText").Text);
                Assert.Equal("1", scene.Named<TextBlock>("AwayCountText").Text);
                Assert.Equal("1", scene.Named<TextBlock>("LockedCountText").Text);
            });

    [Fact]
    public void TheStrings_ResolveInBothCultures()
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

    // The texts of one column start, or end, at the same place on every line that has one.
    private static void AssertColumn(Grid[] lines, string column, Func<TextBlock, double> edge)
    {
        double[] places =
        [
            .. lines.SelectMany(line => line.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Classes.Contains(column) && text.IsEffectivelyVisible)
                .Select(text => text.TranslatePoint(new Point(edge(text), 0), line)!.Value.X)),
        ];

        Assert.True(places.Length > 5, $"{column}: {places.Length} texts");
        Assert.True(places.Max() - places.Min() <= 1.0, $"{column}: from {places.Min()} to {places.Max()}");
    }

    private static Guid Member(int i) => new($"01930000-0000-7000-8000-0000000d{i:x4}");

    private static AgentAvailabilityItem Row(Guid id, AgentAvailability a, bool online = true, int unreplied = 0) => new(id, a, online, unreplied);

    // What a screen reader is told beside the name.
    private static string? Description(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetHelpText();

    private static Color ColorOf(IBrush? brush) => Assert.IsType<ISolidColorBrush>(brush, exactMatch: false).Color;

    // The app's palette and control styles, which the headless application does not install.
    private static void Style(Window window)
    {
        Uri theme = new("avares://Nx.UI.Components/Themes/ThemeResources.axaml");
        window.Resources.MergedDictionaries.Add(new ResourceInclude(theme) { Source = theme });
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static (IWorkspaceSession Session, FakeClient Client, Action<string[]> Grant) Session(string[] permissions, AgentAvailabilityItem[] rows)
    {
        FakeClient client = new();
        client.Rows.AddRange(rows);
        IWorkspaceSession session = new EmptyListSession().Session;
        OmnichannelPermissionSet set = OmnichannelPermissionSet.Create(permissions);
        _ = session.OmnichannelPermissions.Returns(_ => set);
        _ = session.AgentAvailabilityClient.Returns(client);
        List<ConversationMemberItem> directory =
        [
            new() { MemberId = s_me, DisplayName = "Tôi" },
            new() { MemberId = s_lan, DisplayName = "Lan" },
            new() { MemberId = s_minh, DisplayName = "Minh" },
        ];
        directory.AddRange(Enumerable.Range(0, 29).Select(static i => new ConversationMemberItem
        {
            MemberId = Member(i),
            DisplayName = $"Nguyễn Thị Một Cái Tên Rất Dài Không Vừa Một Dòng {i}",
        }));
        DirectoryStub.Answers(session, directory);

        void Grant(string[] granted)
        {
            set = OmnichannelPermissionSet.Create(granted);
            session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(set);
        }

        return (session, client, Grant);
    }

    private static async Task RunAsync(int width, string[] permissions, AgentAvailabilityItem[] rows, Action<Scene> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                (IWorkspaceSession session, FakeClient client, Action<string[]> grant) = Session(permissions, rows);
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view });
                    Style(window);
                    window.Show();
                    try
                    {
                        Pump();

                        // As in the app: the views are on screen before the account is.
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        Pump();
                        body(new Scene(window, shell, client, grant));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(Window window, AppShellViewModel shell, FakeClient client, Action<string[]> grant)
    {
        public Window Window => window;

        public FakeClient Client => client;

        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        public ConversationListView List => window.GetVisualDescendants().OfType<ConversationListView>().Single();

        public Button StatusRow => this.Named<Button>("AgentStatusRow");

        public Border Dialog => this.Named<Border>("Backdrop", typeof(AgentStatusDialogView));

        // The dialog is only built when it is first opened, so before that there is no part of it to look for.
        public bool IsDialogShown => window.GetVisualDescendants().OfType<AgentStatusDialogView>().Any(static view => view.IsEffectivelyVisible);

        public T Named<T>(string name, Type? within = null)
            where T : Control
            => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name
                && (within is null || c.GetVisualAncestors().Any(a => a.GetType() == within)));

        public void Pump() => AgentStatusRowAndDialogHeadlessTests.Pump();

        public void Grant(string[] permissions)
        {
            grant(permissions);
            this.Pump();
        }

        public void SwitchTo(WorkspaceSection section)
        {
            this.Vm.SwitchSectionCommand.Execute(section);
            this.Pump();
        }

        public Color Brush(string key)
        {
            Assert.True(window.TryFindResource(key, window.ActualThemeVariant, out object? brush), key);
            return ColorOf(brush as IBrush);
        }

        public double Top(Control control) => control.TranslatePoint(default, window)!.Value.Y;

        public Point Center(Control control)
            => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

        public void Click(Point at)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            this.Pump();
        }

        public void Touch(Point at)
        {
            IHeadlessTouchPointer finger = window.TouchBegin(at);
            window.TouchEnd(finger, at);
            this.Pump();
        }

        public void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            this.Pump();
        }

        // What Avalonia raises on the top level when Android asks to go back.
        public bool Back()
        {
            RoutedEventArgs e = new(TopLevel.BackRequestedEvent);
            window.RaiseEvent(e);
            this.Pump();
            return e.Handled;
        }

        public void OpenByMouse()
        {
            if (this.Vm.Navigation.ActiveSection != WorkspaceSection.Omnichannel)
            {
                this.SwitchTo(WorkspaceSection.Omnichannel);
            }

            this.Click(this.Center(this.StatusRow));
            Assert.True(this.Dialog.IsEffectivelyVisible, "did not open");
        }
    }
}
