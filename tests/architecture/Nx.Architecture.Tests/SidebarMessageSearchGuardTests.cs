// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural locks for the sidebar-wide message search (client-only slice).</summary>
public sealed class SidebarMessageSearchGuardTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static string Collaborator() => Read("ui", "Nx.UI.ViewModels", "Workspace", "SidebarMessageSearchViewModel.cs");

    [Fact]
    public void SidebarMessageSearchViewModel_IsAnIndependentCollaborator()
    {
        string source = Collaborator();

        foreach (string forbidden in new[] { "WorkspaceViewModel", "RoomStateCache", "IUIDispatcher", "Dispatcher", "Task.Run", "System.Reflection", "SearchScope" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SidebarMessageSearchViewModel_DebouncesOnTheInjectedTimeProvider()
    {
        string source = Collaborator();

        Assert.Contains("Task.Delay(", source, StringComparison.Ordinal);
        Assert.Contains("_time", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Thread.Sleep", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DateTime.Now", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DateTimeOffset.Now", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SidebarMessageSearchViewModel_SearchesAllRoomsThroughTheExistingSessionMethod()
    {
        string source = Collaborator();

        Assert.Contains("SearchRoomMessagesAsync(Guid.Empty", source, StringComparison.Ordinal);
        Assert.Contains("MessageJumpCoordinator", source, StringComparison.Ordinal);
        Assert.Contains("SearchSnippetBuilder", source, StringComparison.Ordinal);

        string opcodes = Read("contracts", "Nx.Contracts.Chat", "ChatOpCode.cs");
        int count = opcodes.Split("SearchRoomMessages =", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, count);
    }

    [Fact]
    public void Facade_ForwardsSidebarQueryToMessageSearch_WithoutNewPartials()
    {
        Assert.Contains("MessageSearch.SetQuery(", Read("ui", "Nx.UI.ViewModels", "Workspace", "WorkspaceViewModel.Sidebar.cs"), StringComparison.Ordinal);

        string[] allowed =
        [
            "Avatars", "Composer", "Connection", "Contacts", "Details", "Modals", "Omnichannel", "RoomModals", "Sidebar", "Timeline",
        ];
        string dir = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");
        string[] actual = [.. Directory.EnumerateFiles(dir, "WorkspaceViewModel.*.cs").Select(f => Path.GetFileName(f).Split('.')[1]).Order(StringComparer.Ordinal)];
        Assert.Equal([.. allowed.Order(StringComparer.Ordinal)], actual);
    }

    [Fact]
    public void InChatSearch_StaysRoomScoped()
    {
        Assert.DoesNotContain("AllChats", Read("ui", "Nx.UI.ViewModels", "Workspace", "RoomInChatSearchViewModel.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("IsAllChatsScope", Read("ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationListView_HostsMessageResultsPanel()
    {
        string axaml = Read("ui", "Nx.UI.Components", "Views", "ConversationListView.axaml");

        Assert.Contains("x:Name=\"SidebarSearchResults\"", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SidebarMessageResults\"", axaml, StringComparison.Ordinal);
        Assert.Contains("MessageSearch.Results", axaml, StringComparison.Ordinal);
        Assert.Contains("L.SidebarSearchMessagesHeader", axaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SidebarSearchStrings_ExistInBothResx()
    {
        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            string resx = Read("ui", "Nx.UI.Core", "Resources", file);
            foreach (string key in new[] { "SidebarSearchRoomsHeader", "SidebarSearchMessagesHeader", "SidebarSearchNoMessages", "SidebarSearchSearching" })
            {
                Assert.Contains($"<data name=\"{key}\"", resx, StringComparison.Ordinal);
            }
        }
    }
}
