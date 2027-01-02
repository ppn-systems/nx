// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation.Provider;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>The head of the list belongs to its section, and both ways into the friend request dialog work in the view.</summary>
[Collection("Headless")]
public sealed class CustomerListHeadHeadlessTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000f502");
    private static readonly Guid s_lookup = Guid.Parse("01930000-0000-7000-8000-00000000f503");

    private static readonly string[] s_colleagueButtons = ["NewDirectChatButton", "CreateGroupButton", "BrowseGroupsButton", "MobileListPlusButton"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SwitchingTheSection_ChangesTheButtonsAtOnce(bool compact)
        => RunAsync(compact, async (stage) =>
        {
            string[] internalButtons = compact ? ["MobileListPlusButton"] : ["NewDirectChatButton", "CreateGroupButton", "BrowseGroupsButton"];
            stage.AssertHead(internalButtons);
            double searchWithButtons = stage.SearchWidth();

            await stage.InboxAsync().ConfigureAwait(true);
            stage.AssertHead("AddCustomerFriendButton");

            await stage.SectionAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            stage.AssertHead(internalButtons);
            Assert.Equal(searchWithButtons, stage.SearchWidth());
        }, Customer(s_first));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WithoutAnAccountThatOffersRequests_TheSearchBoxTakesTheRoom(bool compact)
        => RunAsync(compact, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);

            stage.AssertHead();
            Grid head = (Grid)stage.Button("AddCustomerFriendButton").Parent!;
            Assert.Equal(head.Bounds.Width, stage.SearchWidth(), 1.0);
        }, Customer(s_first) with { ExternalChannel = ChannelKind.FacebookPage });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheHeadButton_OpensByKeyboard_AndGetsTheFocusBack(bool compact)
        => RunAsync(compact, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            Button button = stage.Button("AddCustomerFriendButton");
            Assert.Equal("Kết bạn qua SĐT", ControlAutomationPeer.CreatePeerForElement(button).GetName());
            Assert.Equal("Kết bạn qua SĐT", ToolTip.GetTip(button));

            stage.Press(button);
            Assert.True(stage.Dialog.IsOpen);
            Assert.True(stage.DialogView.IsEffectivelyVisible);
            Assert.Equal("Tài khoản 1", stage.Named<TextBlock>("FriendRequestAccountName").Text);
            Assert.False(stage.Named<ComboBox>("FriendRequestAccountChoice").IsEffectivelyVisible);

            stage.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(stage.Dialog.IsOpen);
            Assert.Same(button, stage.Window.FocusManager!.GetFocusedElement());
        }, Customer(s_first));

    [Fact]
    public Task TwoAccounts_ThePickedOneIsAsked_AndCannotChangeWhileItAnswers()
        => RunAsync(false, async stage =>
        {
            TaskCompletionSource<ChannelFriendRequestStart> answer = new();
            _ = stage.Client.FindByPhoneAsync(s_second, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
            await stage.InboxAsync().ConfigureAwait(true);
            stage.Press(stage.Button("AddCustomerFriendButton"));

            ComboBox choice = stage.Named<ComboBox>("FriendRequestAccountChoice");
            Assert.True(choice.IsEffectivelyVisible);
            AutomationPeer box = AutomationTree.Peer(choice);
            choice.SelectedItem = null;
            Assert.Empty(box.GetProvider<ISelectionProvider>()!.GetSelection());
            choice.SelectedItem = stage.Dialog.Accounts.Single(option => option.AccountId == s_second);
            Dispatcher.UIThread.RunJobs();
            string chosen = stage.Dialog.SelectedAccount!.Name;
            Assert.Equal(stage.Dialog.L.FriendRequestAccountLabel, box.GetName());
            Assert.Equal(chosen, box.GetProvider<IValueProvider>()!.Value);
            AutomationPeer said = Assert.Single(box.GetProvider<ISelectionProvider>()!.GetSelection());
            Assert.Equal(chosen, said.GetName());
            Assert.Same(box, said.GetParent());

            // A screen reader that already holds the choice is told when its words change.
            List<object?> renamed = [];
            said.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutomationElementIdentifiers.NameProperty)
                {
                    renamed.Add(e.NewValue);
                }
            };
            choice.SelectedItem = stage.Dialog.Accounts.Single(option => option.AccountId != s_second);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([said.GetName()], renamed);
            Assert.NotEqual(chosen, said.GetName());
            choice.SelectedItem = stage.Dialog.Accounts.Single(option => option.AccountId == s_second);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(chosen, renamed[^1]);
            Assert.Equal(2, renamed.Count);

            choice.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            ComboBoxItem[] offered = [.. choice.GetRealizedContainers().Cast<ComboBoxItem>()];
            Assert.Equal(stage.Dialog.Accounts.Select(a => a.Name), offered.Select(i => AutomationTree.Peer(i).GetName()));
            Array.ForEach(offered, i => AutomationTree.AssertSaidOnce(AutomationTree.Peer(i)));
            // Open, the choice is the entry itself again.
            Assert.Same(
                AutomationTree.Peer(offered[choice.SelectedIndex]),
                Assert.Single(box.GetProvider<ISelectionProvider>()!.GetSelection()));
            choice.IsDropDownOpen = false;
            stage.Dialog.PhoneInput = "0901234567";
            stage.Dialog.FindCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(choice.IsEffectivelyEnabled);
            _ = await stage.Client.Received(1).FindByPhoneAsync(s_second, "0901234567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
            answer.SetResult(new ChannelFriendRequestStart(OpStatus.Forbidden, ChannelFriendRequestRefusal.None, s_lookup));
            Dispatcher.UIThread.RunJobs();
            Assert.True(choice.IsEffectivelyEnabled);
        }, Customer(s_first), Customer(s_second, 101));

    [Fact]
    public Task TheAccountLeavingTheList_ClosesTheDialogAndHidesTheButton()
        => RunAsync(false, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            stage.Press(stage.Button("AddCustomerFriendButton"));
            stage.Dialog.PhoneInput = "0901234567";

            stage.Server.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(Customer(s_first).RoomId, false);
            Dispatcher.UIThread.RunJobs();

            Assert.False(stage.Dialog.IsOpen);
            Assert.Equal(string.Empty, stage.Dialog.PhoneInput);
            stage.AssertHead();
        }, Customer(s_first));

    [Fact]
    public Task TheFirstConversationOfAnAccount_BringsTheButton()
        => RunAsync(false, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            stage.AssertHead();

            stage.Server.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Customer(s_first));

            stage.AssertHead("AddCustomerFriendButton");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TwoAccounts_OnlyTheConversationOnScreenPreselectsItsAccount(bool compact)
        => RunAsync(compact, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            await stage.Workspace.SelectRoomAsync(Customer(s_second, 101).RoomId).ConfigureAwait(true);

            // A phone goes back to the list before its head can be pressed.
            if (compact)
            {
                stage.Workspace.BackToConversationListCommand.Execute(null);
            }

            stage.Press(stage.Button("AddCustomerFriendButton"));

            Assert.Equal(compact ? null : s_second, stage.Dialog.SelectedAccount?.AccountId);
        }, Customer(s_first), Customer(s_second, 101));

    [Fact]
    public Task TwoAccountsNonePickedAndOneLeaving_NamesTheOneLeftInTheView()
        => RunAsync(true, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            stage.Press(stage.Button("AddCustomerFriendButton"));
            stage.Dialog.PhoneInput = "0901234567";

            stage.Server.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(Customer(s_second, 101).RoomId, false);
            Dispatcher.UIThread.RunJobs();

            TextBlock name = stage.Named<TextBlock>("FriendRequestAccountName");
            Assert.True(name.IsEffectivelyVisible);
            Assert.False(string.IsNullOrEmpty(name.Text));
            Assert.False(stage.Named<ComboBox>("FriendRequestAccountChoice").IsEffectivelyVisible);
            Assert.True(stage.Dialog.FindCommand.CanExecute(null));
        }, Customer(s_first), Customer(s_second, 101));

    // The customer conversation on screen goes with the right to read it, and its own rule closes the dialog first.
    [Fact]
    public Task CustomerAccessGoing_ClosesTheListDialogAndForgetsTheNumber()
        => RunAsync(false, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            await stage.Workspace.SelectRoomAsync(Customer(s_first).RoomId).ConfigureAwait(true);
            stage.Press(stage.Button("AddCustomerFriendButton"));
            stage.Dialog.PhoneInput = "0901234567";

            stage.Server.Session.CustomerAccessChanged += Raise.Event<Action<bool>>(true);
            Dispatcher.UIThread.RunJobs();

            Assert.False(stage.Dialog.IsOpen);
            Assert.Equal(string.Empty, stage.Dialog.PhoneInput);
        }, Customer(s_first));

    [Fact]
    public Task TheRightGoing_ClosesTheDialog()
        => RunAsync(false, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            stage.Press(stage.Button("AddCustomerFriendButton"));

            stage.Server.Rights(OmnichannelPermissions.Read);
            Dispatcher.UIThread.RunJobs();

            Assert.False(stage.Dialog.IsOpen);
            stage.AssertHead();
        }, Customer(s_first));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FromAConversation_ItsAccountIsUsedWithoutAChoice(bool compact)
        => RunAsync(compact, async stage =>
        {
            await stage.InboxAsync().ConfigureAwait(true);
            await stage.Workspace.SelectRoomAsync(Customer(s_second, 101).RoomId).ConfigureAwait(true);
            stage.Workspace.ToggleDetailsPaneCommand.Execute(null);
            if (!compact && !stage.Workspace.Navigation.IsDetailsPaneOpen)
            {
                stage.Workspace.ToggleDetailsPaneCommand.Execute(null);
            }

            Dispatcher.UIThread.RunJobs();
            Button entry = stage.View.GetVisualDescendants().OfType<Button>()
                .Single(button => button.IsEffectivelyVisible && button.Command == stage.Dialog.OpenCommand);

            stage.Press(entry);

            Assert.True(stage.DialogView.IsEffectivelyVisible);
            Assert.False(stage.Dialog.IsFromList);
            Assert.False(stage.Named<StackPanel>("FriendRequestAccount").IsEffectivelyVisible);
        }, Customer(s_first), Customer(s_second, 101));

    private static ConversationRoomItem Customer(Guid account, int id = 100)
        => EmptyListSession.Customer(id) with { ExternalChannel = ChannelKind.ZaloPersonal, ChannelAccountId = account };

    private static async Task RunAsync(bool compact, Func<Stage, Task> test, params ConversationRoomItem[] rooms)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                EmptyListSession server = new("chat.channel.join_public");
                IChannelFriendRequestClient client = Substitute.For<IChannelFriendRequestClient>();
                _ = server.Session.FriendRequestClient.Returns(client);
                server.Served(rooms);
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(),
                    startInWorkspace: false,
                    localization: new LocalizationService { Locale = AppLocale.Vietnamese });
                // The shell hears the width first, as in the app: it tells the workspace.
                shell.SetCompactLayout(compact);
                await shell.AttachSessionAsync(server.Session).ConfigureAwait(true);
                WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                WorkspaceView view = new() { DataContext = shell };
                Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 1200, Height = 844, Content = view });
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    await test(new Stage(server, client, workspace, view, window)).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed record Stage(EmptyListSession Server, IChannelFriendRequestClient Client, WorkspaceViewModel Workspace, WorkspaceView View, Window Window)
    {
        public ChannelFriendRequestDialogViewModel Dialog => this.Workspace.CustomerInfo.ChannelFriendRequestDialog;

        public ChannelFriendRequestDialogView DialogView => this.View.GetVisualDescendants().OfType<ChannelFriendRequestDialogView>().Single();

        public T Named<T>(string name)
            where T : Control
            => this.DialogView.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        private ConversationListView List => this.View.GetVisualDescendants().OfType<ConversationListView>().Single(list => list.IsEffectivelyVisible);

        public Button Button(string name) => this.List.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);

        public double SearchWidth()
            => this.List.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "SearchInput")
                .GetVisualAncestors().OfType<Border>().First(border => border.Parent is Grid).Bounds.Width;

        public async Task InboxAsync()
        {
            this.Server.Rights(OmnichannelPermissions.Read, OmnichannelPermissions.FriendRequestSend);
            await this.SectionAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        }

        public async Task SectionAsync(WorkspaceSection section)
        {
            await this.Workspace.SwitchSectionCommand.ExecuteAsync(section).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
        }

        public void AssertHead(params string[] shown)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(shown, s_colleagueButtons.Prepend("AddCustomerFriendButton").Where(name => this.Button(name).IsEffectivelyVisible));
        }

        public void Press(Button button)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.Focus(NavigationMethod.Tab));
            this.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
