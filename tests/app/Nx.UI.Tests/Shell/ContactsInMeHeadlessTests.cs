// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>A phone has no tab for the contacts: they open from the Me page and from the plus menu of the chat list.</summary>
[Collection("Headless")]
public sealed class ContactsInMeHeadlessTests
{
    [Fact]
    public Task ByTaps_MeOpensTheContacts_AndEveryWayBackLeadsToMe()
        => RunAsync(390, scene =>
        {
            scene.Tap("MobileTabMeButton");
            scene.Tap("MobileMeContactsButton");

            Assert.Equal(WorkspaceSection.Contacts, scene.Section);
            Assert.Contains("active", scene.Button("MobileTabMeButton").Classes);
            Assert.True(scene.Named<Control>("MobileBottomTabBar").IsEffectivelyVisible);
            Button back = scene.Button("MobileContactsBackButton");
            Assert.Equal(new Size(44, 44), back.Bounds.Size);
            Assert.Equal(scene.Shell.L.BackTooltip, AutomationProperties.GetName(back));
            Assert.Equal("Tìm trong danh bạ", scene.Named<TextBox>("MobileContactsFriendsSearch").PlaceholderText);

            scene.Tap("MobileContactsBackButton");
            Assert.Equal(WorkspaceSection.PersonalMe, scene.Section);

            scene.Tap("MobileMeContactsButton");
            scene.Tap("MobileTabMeButton");
            Assert.Equal(WorkspaceSection.PersonalMe, scene.Section);

            scene.Tap("MobileMeContactsButton");
            scene.Vm.Contacts.Friends.FriendsSearchQuery = "an";
            Assert.True(scene.Back());
            Assert.Equal((WorkspaceSection.Contacts, string.Empty), (scene.Section, scene.Vm.Contacts.Friends.FriendsSearchQuery));
            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.PersonalMe, scene.Section);
            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.InternalChat, scene.Section);
            Assert.False(scene.Back());
        });

    [Fact]
    public Task ThePlusMenu_OpensTheContacts_ClosesItself_AndBackReturnsToTheChats()
        => RunAsync(390, scene =>
        {
            foreach (bool bySystem in (bool[])[true, false])
            {
                scene.Tap("MobileListPlusButton");
                scene.Tap("MobilePlusContactsItem");

                Assert.Equal(WorkspaceSection.Contacts, scene.Section);
                Assert.Empty(scene.Window.GetVisualDescendants().OfType<OverlayPopupHost>());
                // The plus button went with its list, and nothing that cannot be seen keeps the focus.
                Assert.Null(scene.Window.FocusManager!.GetFocusedElement());

                if (bySystem)
                {
                    Assert.True(scene.Back());
                }
                else
                {
                    scene.Tap("MobileContactsBackButton");
                }

                Assert.Equal(WorkspaceSection.InternalChat, scene.Section);
            }

            Assert.False(scene.Back());
        });

    [Fact]
    public Task ChosenByKeyboardInThePlusMenu_TheNextTabIsTheBackButtonOfTheContacts()
        => RunAsync(390, scene =>
        {
            scene.Tap("MobileListPlusButton");
            Assert.True(scene.Button("MobilePlusContactsItem").Focus(NavigationMethod.Tab));
            scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            scene.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            scene.Pump();
            Assert.Equal(WorkspaceSection.Contacts, scene.Section);

            scene.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            scene.Pump();

            Assert.Same(scene.Button("MobileContactsBackButton"), scene.Window.FocusManager!.GetFocusedElement());
        });

    [Theory]
    [InlineData(0, null)]
    [InlineData(3, "3")]
    [InlineData(120, "99+")]
    public Task ThePendingCount_StandsOnTheTab_TheRowAndTheMenuEntry(int pending, string? badge)
        => RunAsync(390, scene =>
        {
            scene.Vm.Contacts.PendingTotalCount = pending;
            scene.Pump();
            string Name(string label) => badge is null ? label : scene.Shell.L.Format("ContactsTabPendingFormat", label, pending);
            void Shows(Control holder)
            {
                string[] texts = [.. holder.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
                Assert.Equal(badge is null ? [] : [badge], texts.Where(static t => t.Length > 0 && char.IsDigit(t[0])));
            }

            scene.Tap("MobileListPlusButton");
            Button entry = scene.Button("MobilePlusContactsItem");
            Assert.Equal(Name("Danh bạ"), AutomationProperties.GetName(entry));
            Shows(entry);
            Assert.True(scene.Back());

            Button tab = scene.Button("MobileTabMeButton");
            Assert.Equal(Name("Cá nhân"), AutomationProperties.GetName(tab));
            Shows(tab);

            scene.Tap("MobileTabMeButton");
            Button row = scene.Button("MobileMeContactsButton");
            Assert.Equal(Name("Danh bạ"), AutomationProperties.GetName(row));
            Shows(row);
            Assert.All(row.GetVisualDescendants().OfType<TextBlock>(), static t => Assert.True(t.FontSize >= 12));
        });

    [Theory]
    [InlineData(320, true)]
    [InlineData(360, true)]
    [InlineData(390, true)]
    [InlineData(320, false)]
    [InlineData(360, false)]
    [InlineData(390, false)]
    public Task TheBar_SharesItsWidthEvenly_AndCutsNoText(int width, bool mayRead)
        => RunAsync(width, scene =>
        {
            if (!mayRead)
            {
                scene.Session.SetOmnichannelPermissions(OmnichannelPermissionSet.Empty);
                scene.Pump();
            }

            Border bar = scene.Named<Border>("MobileBottomTabBar");
            Button[] tabs = [.. bar.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];

            Assert.Equal(
                mayRead
                    ? ["MobileTabMessagesButton", "MobileTabSupportButton", "MobileTabCustomersButton", "MobileTabMeButton"]
                    : ["MobileTabMessagesButton", "MobileTabMeButton"],
                tabs.Select(static b => b.Name));
            Assert.All(tabs, tab =>
            {
                Assert.InRange(tab.Bounds.Width, (width / (double)tabs.Length) - 1, (width / (double)tabs.Length) + 1);
                Assert.True(tab.Bounds.Height >= 44);
                TextBlock label = tab.GetVisualDescendants().OfType<TextBlock>().First(static t => t.IsEffectivelyVisible && !char.IsDigit(t.Text![0]));
                Assert.True(label.TextLayout.WidthIncludingTrailingWhitespace <= label.Bounds.Width + 0.5, $"{label.Text} is cut");
                Assert.True(label.Bounds.Width <= tab.Bounds.Width, $"{label.Text} is wider than its tab");
            });
            ViewPictures.Save(scene.Window, $"bar-{width}{(mayRead ? string.Empty : "-without-right")}");
        });

    [Theory]
    [InlineData(400, WorkspaceSection.InternalChat)]
    [InlineData(1320, WorkspaceSection.Omnichannel)]
    public Task LosingTheRight_OnTheInbox_SendsAPhoneToTheChats(int width, WorkspaceSection stays)
        => RunAsync(width, scene =>
        {
            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
            scene.Pump();

            scene.Session.SetOmnichannelPermissions(OmnichannelPermissionSet.Empty);
            scene.Pump();

            Assert.Equal(stays, scene.Section);
        });

    [Fact]
    public Task TheRightLostOnAWideInbox_AndThenNarrowed_ShowsTheChats()
        => RunAsync(1320, scene =>
        {
            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
            scene.Pump();
            scene.Session.SetOmnichannelPermissions(OmnichannelPermissionSet.Empty);
            scene.Pump();
            Assert.Equal(WorkspaceSection.Omnichannel, scene.Section);

            scene.Window.Width = 390;
            scene.Pump();

            Assert.True(scene.Vm.Navigation.IsCompactLayout);
            Assert.Equal(WorkspaceSection.InternalChat, scene.Section);
            Assert.Contains("active", scene.Button("MobileTabMessagesButton").Classes);
        });

    [Fact]
    public Task OpenedWide_AndThenNarrowed_TheContactsStay_AndLeadBackToMe()
        => RunAsync(1320, scene =>
        {
            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.Contacts);
            scene.Pump();

            scene.Window.Width = 390;
            scene.Pump();

            Assert.True(scene.Vm.Navigation.IsCompactLayout);
            Assert.Equal(WorkspaceSection.Contacts, scene.Section);
            Assert.Contains("active", scene.Button("MobileTabMeButton").Classes);
            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.PersonalMe, scene.Section);
        });

    [Fact]
    public Task TheTappedTab_IsLitInTheFirstFrame()
        => RunAsync(390, scene =>
        {
            Button me = scene.Button("MobileTabMeButton");
            ContentPresenter presenter = me.GetVisualDescendants().OfType<ContentPresenter>().First(static p => p.Name == "PART_ContentPresenter");
            Color accent = ((ISolidColorBrush)me.FindResource(me.ActualThemeVariant, "Nx.Accent")!).Color;
            Assert.NotEqual(accent, ((ISolidColorBrush)presenter.Foreground!).Color);

            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.PersonalMe);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(accent, ((ISolidColorBrush)presenter.Foreground!).Color);
        });

    [Fact]
    public Task ASearchLeftInTheChatList_IsNotRunOnTheContacts()
        => RunAsync(390, scene =>
        {
            scene.Vm.ConversationList.SearchQuery = "an";
            scene.Pump();
            Assert.True(scene.Vm.ConversationList.MessageSearch.IsActive);

            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.Contacts);
            scene.Pump();
            Assert.False(scene.Vm.ConversationList.MessageSearch.IsActive);
            Assert.Empty(scene.Vm.ConversationList.MessageSearch.Results);

            scene.Vm.SwitchSectionCommand.Execute(WorkspaceSection.InternalChat);
            scene.Pump();
            Assert.True(scene.Vm.ConversationList.MessageSearch.IsActive);
        });

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task ThePictures_OfMeTheContactsAndThePlusMenu(int width)
        => RunAsync(width, scene =>
        {
            scene.Vm.Contacts.PendingTotalCount = 3;
            scene.Tap("MobileListPlusButton");
            Button entry = scene.Button("MobilePlusContactsItem");
            OverlayPopupHost menu = entry.GetVisualAncestors().OfType<OverlayPopupHost>().First();
            double left = menu.TranslatePoint(default, scene.Window)!.Value.X;
            Assert.True(left >= 0 && left + menu.Bounds.Width <= width, $"the menu is at {left}, {menu.Bounds.Width} wide");
            ViewPictures.Save(scene.Window, $"plus-menu-{width}");
            Assert.True(scene.Back());

            scene.Tap("MobileTabMeButton");
            ViewPictures.Save(scene.Window, $"me-{width}");

            scene.Tap("MobileMeContactsButton");
            TextBox search = scene.Named<TextBox>("MobileContactsFriendsSearch");
            TextBlock placeholder = search.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "PART_Placeholder");
            // Inside the padding and the frame of the box, which clip what is wider.
            ScrollViewer area = search.GetVisualDescendants().OfType<ScrollViewer>().Single();
            double text = placeholder.TextLayout.WidthIncludingTrailingWhitespace;
            Assert.True(placeholder.IsEffectivelyVisible && text > 0, "no placeholder");
            Assert.True(text <= area.Bounds.Width, $"the placeholder needs {text} of {area.Bounds.Width}");
            ViewPictures.Save(scene.Window, $"contacts-{width}");
        });

    private static async Task RunAsync(int width, Action<Scene> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    shell.SetCompactLayout(width < 780);
                    ShowcaseWorkspaceSession session = new(time);
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    shell.ActiveWorkspace!.L.Locale = AppLocale.Vietnamese;
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 800, Content = view }).Themed();
                    Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                    window.Styles.Add(new StyleInclude(styles) { Source = styles });
                    window.Show();
                    try
                    {
                        Scene scene = new(window, shell, session);
                        if (width < 780)
                        {
                            scene.Vm.BackToConversationListCommand.Execute(null);
                        }

                        scene.Pump();
                        body(scene);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(Window window, AppShellViewModel shell, ShowcaseWorkspaceSession session)
    {
        public Window Window => window;

        public AppShellViewModel Shell => shell;

        public ShowcaseWorkspaceSession Session => session;

        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        public WorkspaceSection Section => this.Vm.Navigation.ActiveSection;

        public T Named<T>(string name)
            where T : Control
            => window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

        public Button Button(string name) => this.Named<Button>(name);

        public void Tap(string name)
        {
            Button button = this.Button(name);
            Assert.True(button.IsEffectivelyVisible, $"{name} is not on screen");
            Point at = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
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

        public void Pump()
        {
            for (int i = 0; i < 4; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }
    }
}
