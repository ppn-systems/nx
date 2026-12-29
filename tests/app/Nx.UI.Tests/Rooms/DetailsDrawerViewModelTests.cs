// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Windows.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "Plain view models and delegates hold no unmanaged resources.")]
public sealed class DetailsDrawerViewModelTests
{
    private sealed class Harness
    {
        public LocalizationService Loc { get; } = new();

        public FakeActiveRoomContext Context { get; } = new();

        public bool Compact { get; set; }

        public bool Direct { get; set; }

        public bool CanManage { get; set; }

        public bool Oversee { get; set; }

        /// <summary>Ordered record of the host callbacks and of the sub-pane changes.</summary>
        public List<string> Calls { get; } = [];

        public DetailsDrawerViewModel Vm { get; }

        public Harness()
        {
            this.Vm = new DetailsDrawerViewModel(
                this.Loc,
                this.Context,
                () => this.Compact,
                () => this.Direct,
                () => this.CanManage,
                () => this.Oversee,
                () => this.Calls.Add("showPane"),
                open => this.Calls.Add(open ? "mobile:true" : "mobile:false"));
            this.Vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DetailsDrawerViewModel.SubPane))
                {
                    this.Calls.Add("subPane:" + this.Vm.SubPane);
                }
            };
        }
    }

    private static bool[] Flags(DetailsDrawerViewModel vm)
        => [vm.IsOverview, vm.IsMembers, vm.IsManageGroup, vm.IsBoard, vm.IsPhotosVideos, vm.IsFiles, vm.IsLinks, vm.IsMutualGroups, vm.IsSearchInChat];

    private static bool[] Expanders(DetailsDrawerViewModel vm)
        => [vm.IsMembersExpanded, vm.IsBoardExpanded, vm.IsPhotosVideosExpanded, vm.IsFilesExpanded, vm.IsLinksExpanded, vm.IsPrivacyExpanded, vm.IsCustomerChannelsExpanded, vm.IsAssigneeExpanded, vm.IsCareExpanded];

    private static ICommand CommandOf(DetailsDrawerViewModel vm, string name) => name switch
    {
        "SearchInChat" => vm.OpenSearchInChatCommand,
        "Members" => vm.OpenMembersCommand,
        "Board" => vm.OpenBoardCommand,
        "PhotosVideos" => vm.OpenPhotosVideosCommand,
        "Files" => vm.OpenFilesCommand,
        "Links" => vm.OpenLinksCommand,
        _ => vm.OpenMutualGroupsCommand,
    };

    [Fact]
    public void Defaults_StartOnOverviewWithEveryExpanderOpen()
    {
        Harness h = new();

        Assert.All(Expanders(h.Vm), static b => Assert.True(b));
        Assert.True(h.Vm.IsOverview);
        Assert.All(Flags(h.Vm)[1..], static b => Assert.False(b));
        Assert.Equal(DetailsSubPane.Overview, h.Vm.SubPane);
    }

    [Theory]
    [InlineData(DetailsSubPane.Overview, 0)]
    [InlineData(DetailsSubPane.Members, 1)]
    [InlineData(DetailsSubPane.ManageGroup, 2)]
    [InlineData(DetailsSubPane.Board, 3)]
    [InlineData(DetailsSubPane.PhotosVideos, 4)]
    [InlineData(DetailsSubPane.Files, 5)]
    [InlineData(DetailsSubPane.Links, 6)]
    [InlineData(DetailsSubPane.MutualGroups, 7)]
    [InlineData(DetailsSubPane.SearchInChat, 8)]
    public void SubPane_Change_SetsExactlyOneFlag(DetailsSubPane pane, int index)
    {
        Harness h = new();
        h.Vm.SubPane = DetailsSubPane.Files;

        h.Vm.SubPane = pane;

        bool[] flags = Flags(h.Vm);
        for (int i = 0; i < flags.Length; i++)
        {
            Assert.Equal(i == index, flags[i]);
        }
    }

    [Fact]
    public void SubPane_Change_RaisesNotificationsInOrder()
    {
        Harness h = new();
        List<string?> names = [];
        h.Vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        h.Vm.SubPane = DetailsSubPane.Board;

        Assert.Equal(
            [
                "SubPane", "IsOverview", "IsMembers", "IsManageGroup", "IsBoard", "IsPhotosVideos", "IsFiles", "IsLinks", "IsMediaStorage",
                "IsMutualGroups", "IsSearchInChat", "HasBackButton", "HeaderTitle",
            ],
            names);
    }

    [Theory]
    [InlineData(DetailsSubPane.Overview, false)]
    [InlineData(DetailsSubPane.Members, false)]
    [InlineData(DetailsSubPane.ManageGroup, false)]
    [InlineData(DetailsSubPane.Board, false)]
    [InlineData(DetailsSubPane.PhotosVideos, true)]
    [InlineData(DetailsSubPane.Files, true)]
    [InlineData(DetailsSubPane.Links, true)]
    [InlineData(DetailsSubPane.MutualGroups, false)]
    [InlineData(DetailsSubPane.SearchInChat, false)]
    public void IsMediaStorage_IsTrueOnlyForTheThreeMediaSubPanes(DetailsSubPane pane, bool expected)
    {
        Harness h = new();
        h.Vm.SubPane = pane;
        Assert.Equal(expected, h.Vm.IsMediaStorage);
    }

    [Fact]
    public void HasBackButton_FollowsSubPaneAndCompactFlag()
    {
        Harness h = new();
        Assert.False(h.Vm.HasBackButton);

        h.Compact = true;
        Assert.True(h.Vm.HasBackButton);

        h.Compact = false;
        h.Vm.SubPane = DetailsSubPane.Links;
        Assert.True(h.Vm.HasBackButton);
    }

    [Theory]
    [InlineData(DetailsSubPane.Members)]
    [InlineData(DetailsSubPane.ManageGroup)]
    [InlineData(DetailsSubPane.Board)]
    [InlineData(DetailsSubPane.PhotosVideos)]
    [InlineData(DetailsSubPane.Files)]
    [InlineData(DetailsSubPane.Links)]
    [InlineData(DetailsSubPane.MutualGroups)]
    [InlineData(DetailsSubPane.SearchInChat)]
    public void HeaderTitle_PerSubPane_UsesTheLocalizedTitle(DetailsSubPane pane)
    {
        Harness h = new();
        h.Vm.SubPane = pane;

        string expected = pane switch
        {
            DetailsSubPane.Members => h.Loc.DetailsMembersHeaderTitle,
            DetailsSubPane.ManageGroup => h.Loc.DetailsManageGroupHeaderTitle,
            DetailsSubPane.Board => h.Loc.DetailsGroupBoardHeaderTitle,
            DetailsSubPane.PhotosVideos or DetailsSubPane.Files or DetailsSubPane.Links => h.Loc.DetailsMediaStorageHeaderTitle,
            DetailsSubPane.MutualGroups => h.Loc.DetailsMutualGroupsHeaderTitle,
            DetailsSubPane.SearchInChat => h.Loc.DetailsSearchChatHeaderTitle,
            DetailsSubPane.Overview => h.Loc.GroupInfoHeaderTitle,
            _ => string.Empty,
        };
        Assert.Equal(expected, h.Vm.HeaderTitle);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public void HeaderTitle_Overview_PrefersCompactThenOmnichannelThenDirectThenGroup(bool compact, bool omnichannel, bool direct)
    {
        Harness h = new() { Compact = compact };
        h.Context.IsOmnichannelRoom = omnichannel;
        h.Direct = direct;

        string expected = compact
            ? h.Loc.MobileDetailsInfoHeader
            : omnichannel
                ? h.Loc.OmnichannelCustomerInfoHeaderTitle
                : direct ? h.Loc.ConversationInfoHeaderTitle : h.Loc.GroupInfoHeaderTitle;
        Assert.Equal(expected, h.Vm.HeaderTitle);
    }

    [Fact]
    public void NotifyLayoutChanged_RaisesBackButtonThenHeaderTitle()
    {
        Harness h = new();
        List<string?> names = [];
        h.Vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        h.Vm.NotifyLayoutChanged();

        Assert.Equal(["HasBackButton", "HeaderTitle"], names);
    }

    [Fact]
    public void NotifyRoomKindChanged_RaisesOnlyHeaderTitle()
    {
        Harness h = new();
        List<string?> names = [];
        h.Vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        h.Vm.NotifyRoomKindChanged();

        Assert.Equal(["HeaderTitle"], names);
    }

    [Fact]
    public void Oversee_OffersNoSearch_AndTheCommandOpensNothing()
    {
        Harness h = new() { Oversee = true, Compact = true };

        Assert.False(h.Vm.OpenSearchInChatCommand.CanExecute(null));
        h.Vm.OpenSearchInChatCommand.Execute(null);

        Assert.Equal(DetailsSubPane.Overview, h.Vm.SubPane);
        Assert.Empty(h.Calls);
    }

    [Fact]
    public void Oversee_ReachedWithTheSearchOpen_ClosesIt()
    {
        Harness h = new();
        h.Vm.OpenSearchInChatCommand.Execute(null);
        Assert.True(h.Vm.IsSearchInChat);

        h.Oversee = true;
        h.Vm.NotifyRoomKindChanged();

        Assert.Equal(DetailsSubPane.Overview, h.Vm.SubPane);
    }

    [Fact]
    public void Back_InSubPane_ReturnsToOverviewAndKeepsMobileDetails()
    {
        Harness h = new() { Compact = true };
        h.Vm.SubPane = DetailsSubPane.Files;
        h.Calls.Clear();

        h.Vm.BackCommand.Execute(null);

        Assert.True(h.Vm.IsOverview);
        Assert.Equal(["subPane:Overview"], h.Calls);
    }

    [Fact]
    public void Back_OnOverview_WhenCompact_ClosesMobileDetails()
    {
        Harness h = new() { Compact = true };

        h.Vm.BackCommand.Execute(null);

        Assert.Equal(["mobile:false"], h.Calls);
    }

    [Fact]
    public void Back_OnOverview_OnDesktop_DoesNothing()
    {
        Harness h = new();

        h.Vm.BackCommand.Execute(null);

        Assert.Empty(h.Calls);
        Assert.True(h.Vm.IsOverview);
    }

    [Theory]
    [InlineData("SearchInChat", true)]
    [InlineData("SearchInChat", false)]
    [InlineData("Members", true)]
    [InlineData("Members", false)]
    public void OpenSearchInChat_AndOpenMembers_ShowPaneBeforeNavigating_AndOpenMobileDetailsOnlyWhenCompact(string command, bool compact)
    {
        Harness h = new() { Compact = compact };

        CommandOf(h.Vm, command).Execute(null);

        List<string> expected = ["showPane"];
        if (compact)
        {
            expected.Add("mobile:true");
        }

        expected.Add("subPane:" + command);
        Assert.Equal(expected, h.Calls);
    }

    [Fact]
    public void OpenManageGroup_WhenNotManager_DoesNothing_WhenManager_ShowsPaneWithoutMobileDetails()
    {
        Harness h = new() { Compact = true };

        h.Vm.OpenManageGroupCommand.Execute(null);
        Assert.Empty(h.Calls);
        Assert.True(h.Vm.IsOverview);

        h.CanManage = true;
        h.Vm.OpenManageGroupCommand.Execute(null);
        Assert.Equal(["showPane", "subPane:ManageGroup"], h.Calls);
    }

    [Theory]
    [InlineData("Board")]
    [InlineData("PhotosVideos")]
    [InlineData("Files")]
    [InlineData("Links")]
    [InlineData("MutualGroups")]
    public void OpenBoardPhotosFilesLinksMutualGroups_ShowPaneAndNavigate(string command)
    {
        Harness h = new() { Compact = true };

        CommandOf(h.Vm, command).Execute(null);

        Assert.Equal(["showPane", "subPane:" + command], h.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Toggle_EachExpander_FlipsOnlyItsOwnFlag(int index)
    {
        Harness h = new();
        ICommand[] toggles =
        [
            h.Vm.ToggleMembersCommand, h.Vm.ToggleBoardCommand, h.Vm.TogglePhotosVideosCommand, h.Vm.ToggleFilesCommand,
            h.Vm.ToggleLinksCommand, h.Vm.TogglePrivacyCommand, h.Vm.ToggleCustomerChannelsCommand, h.Vm.ToggleAssigneeCommand, h.Vm.ToggleCareCommand,
        ];

        toggles[index].Execute(null);

        bool[] flags = Expanders(h.Vm);
        for (int i = 0; i < flags.Length; i++)
        {
            Assert.Equal(i != index, flags[i]);
        }

        toggles[index].Execute(null);
        Assert.All(Expanders(h.Vm), static b => Assert.True(b));
    }
}
