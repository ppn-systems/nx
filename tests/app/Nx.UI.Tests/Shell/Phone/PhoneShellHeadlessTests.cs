// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell.Phone;

/// <summary>Sign-in, Me and settings as a phone shows them, over the real root view.</summary>
[Collection("Headless")]
public sealed class PhoneShellHeadlessTests
{
    [Theory]
    [InlineData("lock screen")]
    [InlineData("rail account menu")]
    [InlineData("rail settings menu")]
    [InlineData("settings menu of a phone")]
    public Task EveryWayToSignOut_AsksFirst_AndSendsNothingUntilAnswered(string way)
        => RunAsync(
            way?.StartsWith("rail", StringComparison.Ordinal) == true ? 1280 : 380,
            s =>
            {
                WorkspaceViewModel signedIn = s.Vm;
                ICommand offer = SignOutOffer(s, way!);

                offer.Execute(null);
                s.Pump();

                Assert.True(s.Shell.IsAskingSignOut);
                Assert.Same(signedIn, s.Shell.ActiveWorkspace);
                Assert.False(s.Shell.SignOutActiveScopeCommand.IsRunning);
                Button confirm = s.Named<Button>("SignOutConfirmButton");
                Assert.DoesNotContain(
                    s.Named<Border>("SignOutQuestion").GetLogicalDescendants().OfType<Control>(),
                    control => DialogBehavior.GetConfirm(control) is not null);

                Button keep = s.Named<Button>("SignOutCancelButton");
                keep.Command!.Execute(null);
                s.Pump();
                Assert.False(s.Shell.IsAskingSignOut);
                Assert.Same(signedIn, s.Shell.ActiveWorkspace);

                offer.Execute(null);
                s.Pump();
                confirm.Command!.Execute(null);
                s.Pump();
                Assert.NotSame(signedIn, s.Shell.ActiveWorkspace);
                return Task.CompletedTask;
            });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LaptopSettings_AreHiddenOnAPhone_AndNotInANarrowDesktopWindow(bool phone)
        => RunAsync(380, s =>
        {
            s.Shell.Settings.IsPhone = phone;
            s.Shell.Settings.IsOpen = true;

            Open(s, SettingsSection.Notification);
            Assert.Equal(!phone, Shows(s, "NotificationSoundRow"));
            Assert.Equal(phone, Shows(s, "PhoneNotificationRow"));

            Open(s, SettingsSection.Utilities);
            Assert.Equal(!phone, Shows(s, "ShortcutSettings"));

            Open(s, SettingsSection.General);
            bool autostart = s.View.GetVisualDescendants().OfType<TextBlock>().Any(block
                => block.IsEffectivelyVisible && block.Text == s.Shell.L.SettingsStartupHeader);
            Assert.Equal(!phone, autostart);
            return Task.CompletedTask;
        });

    [Fact]
    public Task SignInFields_NameTheirKeyboard_ShowThePassword_AndEnterMovesOn()
        => RunAsync(
            380,
            s =>
            {
                Pin(s);
                TextBox server = s.View.GetLogicalDescendants().OfType<TextBox>().First(box => box.Name == "ServerAddressBox");
                TextBox slug = s.Named<TextBox>("SlugBox");
                TextBox email = s.Named<TextBox>("EmailBox");
                TextBox password = s.Named<TextBox>("PasswordBox");

                Assert.Equal(TextInputContentType.Url, TextInputOptions.GetContentType(server));
                Assert.Equal(TextInputReturnKeyType.Go, TextInputOptions.GetReturnKeyType(server));
                Assert.Equal(TextInputContentType.Email, TextInputOptions.GetContentType(email));
                Assert.Equal(TextInputReturnKeyType.Next, TextInputOptions.GetReturnKeyType(slug));
                Assert.Equal(TextInputReturnKeyType.Next, TextInputOptions.GetReturnKeyType(email));
                Assert.Equal(TextInputContentType.Password, TextInputOptions.GetContentType(password));
                Assert.Equal(TextInputReturnKeyType.Done, TextInputOptions.GetReturnKeyType(password));
                Assert.All([slug, email, password], box => Assert.True(box.Bounds.Height >= 48 && box.FontSize >= 16));

                ToggleButton reveal = password.GetVisualDescendants().OfType<ToggleButton>().Single();
                Assert.False(password.RevealPassword);
                reveal.IsChecked = true;
                s.Pump();
                Assert.True(password.RevealPassword);

                _ = slug.Focus();
                Enter(s);
                Assert.Same(email, s.Focused);
                Enter(s);
                Assert.Same(password, s.Focused);
                return Task.CompletedTask;
            },
            workspace: false);

    [Fact]
    public Task SigningIn_IsShownInTheButton_AndAFailureStandsDirectlyAboveIt()
        => RunAsync(
            380,
            s =>
            {
                Pin(s);
                Button signIn = s.Named<Button>("SignInButton");
                Assert.False(Shows(s, "SignInProgress"));

                s.Shell.ChooseServer.IsBusy = true;
                s.Pump();
                Assert.True(Shows(s, "SignInProgress"));
                Assert.Contains(signIn, s.Named<Panel>("SignInProgress").GetVisualAncestors());

                s.Shell.ChooseServer.IsBusy = false;
                s.Shell.ChooseServer.ErrorTitle = "Không đăng nhập được";
                s.Shell.ChooseServer.ErrorMessage = "Email hoặc mật khẩu chưa đúng.";
                s.Shell.ChooseServer.HasError = true;
                s.Pump();

                Border error = s.Named<Border>("SignInError");
                Assert.InRange(s.InView(signIn).Top - s.InView(error).Bottom, 0, 16);
                return Task.CompletedTask;
            },
            workspace: false);

    [Fact]
    public Task ASectionOpenedFromMe_ClosesBackToMe_AndOneOpenedFromTheMenu_GoesBackToTheMenu()
        => RunAsync(380, s =>
        {
            SettingsViewModel settings = s.Shell.Settings;
            s.Shell.OpenSettingsSectionCommand.Execute(SettingsSection.Privacy);
            s.Pump();
            Assert.True(settings.IsOpen);

            settings.BackToMobileMenuCommand.Execute(null);
            s.Pump();
            Assert.False(settings.IsOpen);

            s.Shell.OpenMobileSettingsMenuCommand.Execute(null);
            settings.SelectSectionCommand.Execute(SettingsSection.Privacy);
            settings.BackToMobileMenuCommand.Execute(null);
            s.Pump();
            Assert.True(settings.IsOpen);
            Assert.False(settings.IsMobileSectionDetailOpen);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(320, false)]
    [InlineData(360, false)]
    [InlineData(390, false)]
    [InlineData(360, true)]
    public Task OnAPhone_ControlsTakeAFinger_AndNoTextIsSmallOrCut(int width, bool english)
        => RunAsync(width, s =>
        {
            s.Shell.Settings.IsPhone = true;
            if (english)
            {
                s.Shell.ChooseServer.ToggleLocaleCommand.Execute(null);
            }

            List<string> faults = [];
            s.Vm.Navigation.ActiveSection = WorkspaceSection.PersonalMe;
            s.Pump();
            Measure(s, s.View.GetVisualDescendants().OfType<MobileMeView>().Single(), "me", faults);

            s.Shell.OpenMobileSettingsMenuCommand.Execute(null);
            s.Pump();
            Measure(s, Dialog(s), "menu", faults);
            foreach (SettingsSection section in (SettingsSection[])[
                SettingsSection.General, SettingsSection.AccountSecurity, SettingsSection.Privacy,
                SettingsSection.Notification, SettingsSection.Message, SettingsSection.Utilities,
                SettingsSection.Sync, SettingsSection.Theme, SettingsSection.Performance])
            {
                Open(s, section);
                Measure(s, Dialog(s), section.ToString(), faults);
            }

            s.Shell.Settings.Close();
            s.Shell.AskSignOutCommand.Execute(null);
            s.Pump();
            Measure(s, s.Named<Border>("SignOutQuestion"), "sign out", faults);
            s.Shell.CancelSignOutCommand.Execute(null);

            s.Vm.CreateGroupDialog.IsOpen = true;
            s.Pump();
            Measure(s, s.View.GetVisualDescendants().OfType<CreateGroupDialogView>().Single(), "group", faults);
            s.Vm.CreateGroupDialog.IsOpen = false;

            _ = s.Vm.NewDirectChatDialog.OpenCommand.ExecuteAsync(null);
            s.Pump();
            Measure(s, s.View.GetVisualDescendants().OfType<NewDirectChatDialogView>().Single(), "new chat", faults);

            Assert.Empty(faults);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(true, 5, 100, 80, 110, true)]
    [InlineData(false, 5, 100, 80, 110, false)]
    [InlineData(true, 40, 100, 140, 100, false)]
    [InlineData(true, 5, 100, 50, 100, false)]
    [InlineData(true, 5, 100, 80, 160, false)]
    public void TheEdgeSwipe_IsBackOnlyFromTheLeftEdgeOfAnIPhone(bool isIos, double x, double y, double toX, double toY, bool back)
        => Assert.Equal(back, AppShellView.IsBackSwipe(isIos, new Point(x, y), new Point(toX, toY)));

    [Fact]
    public Task TheEdgeSwipe_LeavesATextBoxAndASidewaysLineToThemselves()
        => RunAsync(380, s =>
        {
            s.View.WatchEdgeSwipe(isIos: true);
            s.OpenConversation();
            Swipe(s, s.Input);
            Assert.True(s.Vm.Navigation.IsMobileConversationOpen, "text box");

            ScrollViewer line = new()
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Content = new Border { Width = 900, Height = 30, Background = Brushes.Transparent },
                Height = 30,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            };
            s.Named<Panel>("ShellContent").Children.Add(line);
            s.Pump();
            Swipe(s, (Control)line.Content);
            Assert.True(s.Vm.Navigation.IsMobileConversationOpen, "sideways line");

            // The same finger anywhere else goes back.
            Swipe(s, s.View);
            Assert.False(s.Vm.Navigation.IsMobileConversationOpen);
            return Task.CompletedTask;
        });

    [Fact]
    public Task TheEdgeSwipe_LeavesTheStepLineOfTheCustomerBoard_AndGoesBackFromThePageBelow()
        => RunAsync(380, s =>
        {
            s.View.WatchEdgeSwipe(isIos: true);
            s.Vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
            s.Vm.Customers.ShowBoardCommand.Execute(null);
            s.Pump();

            Swipe(s, s.Named<ItemsControl>("CustomerStepLine"));
            Assert.Equal(WorkspaceSection.Crm, s.Vm.Navigation.ActiveSection);

            Swipe(s, s.View);
            Assert.NotEqual(WorkspaceSection.Crm, s.Vm.Navigation.ActiveSection);
            return Task.CompletedTask;
        });

    private static void Swipe(PhoneKeyboardScene s, Control on)
    {
        using Pointer finger = new(Pointer.GetNextFreeId(), PointerType.Touch, isPrimary: true);
        PointerPointProperties touching = new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        double y = on.TranslatePoint(new Point(0, Math.Min(10, on.Bounds.Height / 2)), s.View)!.Value.Y;
        on.RaiseEvent(new PointerPressedEventArgs(on, finger, s.View, new Point(10, y), 0, touching, KeyModifiers.None));
        on.RaiseEvent(new PointerEventArgs(
            InputElement.PointerMovedEvent, on, finger, s.View, new Point(90, y), 1, touching, KeyModifiers.None));
        s.Pump();
    }

    [Fact]
    public Task TheBandsOfTheSafeArea_TakeTheColourOfTheHeaderAndTheTabBar()
        => RunAsync(380, s =>
        {
            s.View.Padding = new Thickness(0, 40, 0, 30);
            s.Vm.Navigation.ActiveSection = WorkspaceSection.PersonalMe;
            s.Pump();

            LinearGradientBrush bands = Assert.IsType<LinearGradientBrush>(s.View.Background);
            Assert.Equal(ColorOf(s, "Nx.SidebarBg"), bands.GradientStops[0].Color);
            Assert.Equal(ColorOf(s, "Nx.RailBg"), bands.GradientStops[^1].Color);
            return Task.CompletedTask;
        });

    private static Color ColorOf(PhoneKeyboardScene s, string key)
    {
        Assert.True(s.View.TryFindResource(key, s.Window.ActualThemeVariant, out object? brush));
        return Assert.IsType<ISolidColorBrush>(brush, exactMatch: false).Color;
    }

    private static Control Dialog(PhoneKeyboardScene s)
        => s.View.GetVisualDescendants().OfType<SettingsDialogView>().Single();

    private static void Measure(PhoneKeyboardScene s, Visual root, string screen, List<string> faults)
    {
        foreach (Control control in root.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            if (control.Classes.Contains("tap") && (control.Bounds.Width < 44 || control.Bounds.Height < 44))
            {
                faults.Add($"{screen}: {control.GetType().Name} {AutomationName(control)} {control.Bounds.Size}");
            }

            // Initials and counters are drawn to the size of their circle, not read as text.
            if (control is not TextBlock { Text.Length: > 0 } block
                || control.GetVisualAncestors().Any(a => a.GetType().Name is "AvatarBadgeControl"))
            {
                continue;
            }

            if (block.FontSize < 12)
            {
                faults.Add($"{screen}: {block.FontSize}pt \"{block.Text}\"");
            }

            Rect place = s.InView(block);
            bool cut = block.TextLayout.TextLines.Any(line => line.HasCollapsed)
                || block.TextLayout.Width > block.Bounds.Width + 1
                || place.Right > s.View.Bounds.Width + 0.5;
            if (cut && !block.GetVisualAncestors().OfType<TextBox>().Any())
            {
                faults.Add($"{screen}: cut \"{block.Text}\" {block.TextLayout.Width}>{block.Bounds.Width} {block.TextWrapping} {place.Right}");
            }
        }
    }

    private static string AutomationName(Control control) => Avalonia.Automation.AutomationProperties.GetName(control) ?? "";

    private static void Open(PhoneKeyboardScene s, SettingsSection section)
    {
        s.Shell.Settings.SelectSectionCommand.Execute(section);
        s.Pump();
    }

    private static bool Shows(PhoneKeyboardScene s, string name)
        => s.View.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);

    private static void Enter(PhoneKeyboardScene s)
    {
        ((InputElement)s.Focused!).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        s.Pump();
    }

    private static void Pin(PhoneKeyboardScene s)
    {
        s.Shell.ChooseServer.PinnedServer = new PinnedServerEndpoint
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = new string('a', 64),
        };
        s.Pump();
    }

    // What the button of that way runs. The command is read while its menu is open, when the button holds it.
    private static ICommand SignOutOffer(PhoneKeyboardScene s, string way)
    {
        ICommand ask = s.Shell.AskSignOutCommand;
        if (way == "lock screen")
        {
            KeptParts.BuildAll(s.View);
            s.Pump();
            return s.View.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "LockSignOutButton").Command!;
        }

        if (way == "settings menu of a phone")
        {
            s.Shell.OpenMobileSettingsMenuCommand.Execute(null);
            s.Pump();
            return s.View.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, s.Shell.Settings.SignOutFromMobileCommand)).Command!;
        }

        // The two menus of the rail are flyouts: each is opened to reach what it offers.
        WorkspaceRailView rail = s.View.GetVisualDescendants().OfType<WorkspaceRailView>().Single();
        List<ICommand> found = [];
        foreach (Button opener in rail.GetVisualDescendants().OfType<Button>().Where(b => b.Flyout is Flyout))
        {
            Flyout flyout = (Flyout)opener.Flyout!;
            flyout.ShowAt(opener);
            s.Pump();
            found.AddRange(((Control)flyout.Content!).GetLogicalDescendants().OfType<Button>()
                .Where(b => ReferenceEquals(b.Command, ask)).Select(b => b.Command!));
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(2, found.Count);
        return found[way == "rail account menu" ? 0 : 1];
    }

    private static Task RunAsync(int width, Func<PhoneKeyboardScene, Task> body, bool workspace = true)
        => PhoneKeyboardScene.RunAsync(
            s =>
            {
                // The client's styles, which give a phone its sizes.
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                s.Window.Styles.Add(new StyleInclude(styles) { Source = styles });
                s.Pump();
                return body(s);
            },
            width: width,
            height: 800,
            workspace: workspace);
}
