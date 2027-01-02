// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Filters;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Filters;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>The filter line and panel of the customer inbox in the view.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class InboxFilterHeadlessTests
{
    [Theory]
    [InlineData(316, false, AppLocale.Vietnamese)]
    [InlineData(316, false, AppLocale.English)]
    [InlineData(320, true, AppLocale.Vietnamese)]
    [InlineData(320, true, AppLocale.English)]
    public Task TheLine_FitsWithThreeDigitCounts_AndNothingIsCut(int width, bool compact, AppLocale locale)
        => RunAsync(width, compact, async stage =>
        {
            stage.Scene.Workspace.L.Locale = locale;
            stage.Inbox.PhoneChoices[1].SelectCommand.Execute(null);
            stage.Settle();

            string[] tabs = [.. stage.Tabs().Select(static t => ControlAutomationPeer.CreatePeerForElement(t).GetName())];
            Assert.Equal(
                locale == AppLocale.Vietnamese ? ["Tất cả", "Chưa đọc 99+", "Chưa trả lời 99+"] : ["All", "Unread 99+", "Unanswered 99+"],
                tabs);

            Control[] line = [.. stage.Tabs(), stage.Named<Button>("InboxFilterButton"), stage.Named<Button>("ConversationMoreButton")];
            Rect[] places = [.. line.Select(stage.Place)];
            for (int i = 0; i < places.Length; i++)
            {
                Assert.True(places[i].Left >= 0 && places[i].Right <= width, $"item {i} at {places[i]} leaves the line");
                Assert.True(i == 0 || places[i].Left >= places[i - 1].Right - 0.5, $"item {i} at {places[i]} overlaps the one before: {string.Join(" | ", places.Select(static p => $"{p.Left:F0}-{p.Right:F0}"))} {string.Join(",", line.Select(static c => c.GetType().Name))}");
                Assert.InRange(places[i].Center.Y, places[0].Top, places[0].Bottom);
            }

            // The words of the tabs and the marks on the buttons stand on one line.
            double[] centres =
            [
                // A narrow phone stands a count under its word, so there the word and count together are centred.
                .. stage.Tabs().Select(t => stage.Place(compact ? t.GetVisualDescendants().OfType<StackPanel>().First() : t.GetVisualDescendants().OfType<TextBlock>().First()).Center.Y),
                .. line.Skip(3).Select(b => stage.Place(b.GetVisualDescendants().OfType<PathIcon>().First()).Center.Y),
            ];
            Assert.All(centres, centre => Assert.Equal(centres[0], centre, 1.5));

            foreach (TextBlock text in line.SelectMany(static c => c.GetVisualDescendants().OfType<TextBlock>()).Where(static t => t.IsEffectivelyVisible))
            {
                Assert.True(text.Bounds.Width + 0.5 >= text.DesiredSize.Width - text.Margin.Left - text.Margin.Right, $"'{text.Text}' is cut");
            }

            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task OnAPhone_TheLine_ThePanel_AndRetryAreTallEnoughToTouch()
        => RunAsync(390, true, async stage =>
        {
            foreach (Control control in (Control[])[.. stage.Tabs(), stage.Named<Button>("InboxFilterButton"), stage.Named<Button>("ConversationMoreButton")])
            {
                Assert.True(control.Bounds.Height >= 44, $"{control.Name} is {control.Bounds.Height} high");
            }

            Control panel = stage.Open();
            stage.Inbox.Dates.Choices[4].SelectCommand.Execute(null);
            stage.Settle();
            Control[] touched = [.. panel.GetVisualDescendants().OfType<Control>().Where(static c => c is Button { TemplatedParent: null } or CheckBox or CalendarDatePicker && c.IsEffectivelyVisible)];
            Assert.True(touched.Length >= 12);
            foreach (Control control in touched)
            {
                Assert.True(control.Bounds.Height >= 44, $"{control.GetType().Name} {control.Name} is {control.Bounds.Height} high");
            }

            stage.Client.Answer = static (_, _) => FakeInboxClient.Failed();
            stage.Inbox.Assignee.Choices[2].SelectCommand.Execute(null);
            stage.Settle();

            Button retry = stage.Named<Button>("InboxFilterRetryButton");
            Assert.True(retry.IsEffectivelyVisible);
            Assert.True(retry.Bounds.Height >= 44, $"retry is {retry.Bounds.Height} high");

            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task ThePanel_OpensByKeyboard_AChoiceAppliesWithOneKey_AndEscapeCloses()
        => RunAsync(316, false, async stage =>
        {
            Button button = stage.Named<Button>("InboxFilterButton");
            Assert.Equal("Lọc", ControlAutomationPeer.CreatePeerForElement(button).GetName());
            stage.Press(button);
            Assert.True(button.Flyout!.IsOpen);

            Control panel = stage.Panel();
            Button me = stage.Chip(panel, "Tôi");
            _ = me.Focus(NavigationMethod.Tab);
            stage.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            stage.Settle();

            Assert.True(stage.Inbox.HasChoices);
            Assert.Equal("Tôi, Đã chọn", ControlAutomationPeer.CreatePeerForElement(me).GetName());
            Assert.Equal("Lọc, đang chọn 1", ControlAutomationPeer.CreatePeerForElement(button).GetName());
            Assert.Equal("1", stage.Named<TextBlock>("InboxFilterCount").Text);

            stage.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            stage.Settle();

            Assert.False(button.Flyout.IsOpen);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task TagsAndTheirManagement_AreInThePanel_AndTheElevenTheBoxStaysEmpty()
    {
        List<ConversationLabelItem> tags = [.. Enumerable.Range(0, 11).Select(static i => new ConversationLabelItem
        {
            LabelId = Guid.Parse($"01930000-0000-7000-8000-0000000093{i:D2}"),
            Name = $"thẻ {i}",
            SortOrder = i,
        })];
        return RunAsync(316, false, async stage =>
        {
            Assert.False(stage.Named<Button>("LabelsFilterButton").IsVisible);
            Control panel = stage.Open();
            CheckBox[] boxes = [.. panel.GetVisualDescendants().OfType<CheckBox>()];
            Assert.Equal(11, boxes.Length);
            foreach (CheckBox box in boxes)
            {
                box.IsChecked = true;
            }

            stage.Settle();

            Assert.Equal(10, boxes.Count(static b => b.IsChecked == true));
            Assert.Equal("thẻ 10", ControlAutomationPeer.CreatePeerForElement(boxes[10]).GetName());
            Assert.Equal("Chỉ chọn được 10 thẻ", stage.In<TextBlock>(panel, "InboxTagNotice").Text);
            Assert.True(stage.In<TextBlock>(panel, "InboxTagNotice").IsEffectivelyVisible);

            // Manage tags opens its dialog and the panel makes way.
            stage.Press(stage.In<Button>(panel, "InboxManageTagsButton"));
            Assert.True(stage.Scene.Workspace.ConversationList.OmnichannelLabels.IsDialogOpen);
            Assert.False(stage.Named<Button>("InboxFilterButton").Flyout!.IsOpen);
            await Task.CompletedTask.ConfigureAwait(true);
        }, scene => _ = scene.Session.LoadOmnichannelTagsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(tags)),
            permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Assign]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AMemberIsOffered_OnlyWithTheRightToAssign(bool assigns)
        => RunAsync(316, false, async stage =>
        {
            Control panel = stage.Open();
            Assert.Equal(assigns, panel.GetVisualDescendants().OfType<Button>()
                .Any(static b => b.DataContext is FilterChoiceViewModel { Text: "Đồng nghiệp" } && b.IsEffectivelyVisible));
            Assert.False(stage.In<StackPanel>(panel, "MemberPicker").IsEffectivelyVisible);
            if (assigns)
            {
                stage.Press(stage.Chip(panel, "Đồng nghiệp"));
                Assert.True(stage.In<StackPanel>(panel, "MemberPicker").IsEffectivelyVisible);

                stage.Named<Button>("InboxFilterButton").Flyout!.Hide();
                stage.Settle();

                Assert.False(stage.Inbox.Assignee.IsPickingMember);
            }

            await Task.CompletedTask.ConfigureAwait(true);
        }, permissions: assigns ? [OmnichannelPermissions.Read, OmnichannelPermissions.Assign] : [OmnichannelPermissions.Read]);

    [Fact]
    public Task InTheTeamChat_TheLineIsAsItWas()
        => RunAsync(316, false, async stage =>
        {
            await stage.Scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            stage.Settle();

            Assert.False(stage.Named<Button>("InboxFilterButton").IsEffectivelyVisible);
            Assert.True(stage.Named<Button>("LabelsFilterButton").IsEffectivelyVisible);
            Assert.Equal(2, stage.Tabs().Length);
        });

    [Fact]
    public Task WithoutAnAnswer_TheStripOffersARetry()
        => RunAsync(316, false, async stage =>
        {
            stage.Client.Answer = static (_, _) => FakeInboxClient.Failed();
            stage.Scene.Rooms[1] = stage.Scene.Rooms[1];
            stage.Inbox.Assignee.Choices[2].SelectCommand.Execute(null);
            stage.Settle();

            Grid strip = stage.Named<Grid>("InboxFilterStrip");
            Assert.True(strip.IsEffectivelyVisible);
            Button retry = stage.Named<Button>("InboxFilterRetryButton");
            Assert.Equal("Thử lại", ControlAutomationPeer.CreatePeerForElement(retry).GetName());
            Assert.Equal(28, retry.Bounds.Height);

            stage.Client.Answer = static (_, _) => FakeInboxClient.Page();
            stage.Press(retry);

            Assert.False(strip.IsEffectivelyVisible);
            Assert.Equal(2, stage.Client.Reads.Count);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task TheEndOfTheList_ReadsTheNextPage()
        => RunAsync(316, false, async stage =>
        {
            ConversationRoomItem[] first = [.. Enumerable.Range(0, 30).Select(static i => new ConversationRoomItem
            {
                RoomId = SectionScene.CustomerId(100 + i),
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                Title = $"khách {i}",
                LastActivityAtUtc = SectionScene.Now.AddMinutes(-i),
            })];
            InboxKey key = new(first[^1].RoomId, 1);
            stage.Client.Answer = (_, after) => after is null ? new InboxPage(OpStatus.Ok, first, key) : FakeInboxClient.Page();
            stage.Inbox.Assignee.Choices[2].SelectCommand.Execute(null);
            stage.Settle();
            _ = Assert.Single(stage.Client.Reads);

            ScrollViewer list = stage.Named<ListBox>("ConversationsListBox").GetVisualDescendants().OfType<ScrollViewer>().First();
            list.ScrollToEnd();
            stage.Settle();

            Assert.Equal(key, stage.Client.Reads[^1].After);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static async Task RunAsync(
        int width,
        bool compact,
        Func<Stage, Task> test,
        Action<SectionScene>? arrange = null,
        string[]? permissions = null)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeInboxClient client = new()
                {
                    Totals = new InboxTotals(OpStatus.Ok, 120, 150, 4),
                };
                SectionScene scene = new(1, 2, 1, new FakeSynchronousUIDispatcher(), inbox: client);
                if (permissions is not null)
                {
                    _ = scene.Session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(new HashSet<string>(permissions)));
                }

                arrange?.Invoke(scene);
                await using (scene.ConfigureAwait(true))
                {
                    scene.Workspace.Navigation.IsCompactLayout = compact;
                    await scene.Workspace.InitializeAsync().ConfigureAwait(true);
                    await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    ConversationListView view = new() { DataContext = scene.Workspace };
                    Window window = new() { Width = width, Height = 844, Content = view };
                    _ = window.Themed();
                    Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                    window.Styles.Add(new StyleInclude(styles) { Source = styles });
                    window.Show();
                    try
                    {
                        Stage stage = new(scene, client, view, window);
                        stage.Settle();
                        await test(stage).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed record Stage(SectionScene Scene, FakeInboxClient Client, ConversationListView View, Window Window)
    {
        public InboxFilterViewModel Inbox => this.Scene.Workspace.ConversationList.Inbox;

        public void Settle()
        {
            for (int i = 0; i < 4; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }

        public T Named<T>(string name)
            where T : Control
            => this.View.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

        public T In<T>(Control root, string name)
            where T : Control
            => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

        public Button[] Tabs()
            => [.. this.View.GetVisualDescendants().OfType<Button>().Where(static b => b.DataContext is FilterTabItemViewModel && b.Classes.Contains("tab"))];

        public Rect Place(Control control)
            => new(control.TranslatePoint(default, this.Window)!.Value, control.Bounds.Size);

        public Control Panel() => (Control)((Flyout)this.Named<Button>("InboxFilterButton").Flyout!).Content!;

        public Control Open()
        {
            Button button = this.Named<Button>("InboxFilterButton");
            if (this.Scene.Workspace.Navigation.IsCompactLayout)
            {
                // A phone's button holds no flyout: one left on it would open on the press, over no sheet.
                Assert.Null(button.Flyout);
                return this.OpenSheet(button);
            }

            button.Flyout!.ShowAt(button);
            this.Settle();
            return this.Panel();
        }

        // A phone has no flyout: the press opens the sheet the workspace hosts, stood up here in a window of its own.
        private InboxFilterPanelView OpenSheet(Button button)
        {
            this.Press(button);
            Assert.True(this.Scene.Workspace.FilterSheet.IsInbox);
            FilterSheetView sheet = PhoneSheet.Show(this.Scene.Workspace, this.Window.Width, this.Window.Height);
            this.Settle();
            foreach (Button action in sheet.GetVisualDescendants().OfType<Button>().Where(static b => b.Name is "FilterSheetCloseButton" or "FilterSheetClearButton" or "FilterSheetDoneButton"))
            {
                Assert.True(action.Bounds.Height >= 44, $"{action.Name} is {action.Bounds.Height} high");
            }

            return sheet.GetVisualDescendants().OfType<InboxFilterPanelView>().Single();
        }

        public Button Chip(Control panel, string text)
            => panel.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is FilterChoiceViewModel choice && choice.Text == text);

        public void Press(Button button)
        {
            _ = button.Focus(NavigationMethod.Tab);
            this.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            this.Settle();
        }
    }
}
