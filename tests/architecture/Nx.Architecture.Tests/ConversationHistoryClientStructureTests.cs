// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the client half of "load older history": capability-driven, no new partials, nullable client, layered.</summary>
public sealed class ConversationHistoryClientStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void NoChannelKindMemberLiteral_InTheNewClientFiles()
    {
        string[] files =
        [
            "ui/Nx.UI.Core/Channels/ChannelHistoryPagingPolicy.cs",
            "ui/Nx.UI.ViewModels/Workspace/ConversationHistoryViewModel.cs",
            "app/Nx.Shell/Services/ConversationHistorySessionService.cs",
            "ui/Nx.UI.Core/Models/ConversationHistoryPage.cs",
        ];

        foreach (string file in files)
        {
            Assert.DoesNotContain("ChannelKind.", Read(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoNewPartialOnWorkspaceViewModelOrSocketWorkspaceSession()
    {
        string[] offenders =
        [
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace"), "WorkspaceViewModel.*History*.cs")
                .Concat(Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services"), "SocketWorkspaceSession.*History*.cs"))
                .Select(static f => Path.GetFileName(f)),
        ];

        Assert.True(offenders.Length == 0, "History behaviour belongs in standalone classes: " + string.Join(", ", offenders));
    }

    [Fact]
    public void HistoryClientIsExposedAsANullableProperty_AndShowcaseReturnsNull()
    {
        Assert.Contains("IConversationHistoryClient? ConversationHistoryClient { get; }", Read("ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs"), StringComparison.Ordinal);
        Assert.Contains("ConversationHistoryClient => null", Read("ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs"), StringComparison.Ordinal);
        Assert.Contains("this.ConversationHistoryClient = ", Read("app/Nx.Shell/Services/SocketWorkspaceSession.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ViewModelAndSessionServiceDoNotNameTheSocketSession()
    {
        string viewModel = Read("ui/Nx.UI.ViewModels/Workspace/ConversationHistoryViewModel.cs");
        foreach (string forbidden in new[] { "ISocketSession", "IOmnichannelSocketClient", "Nx.Socket" })
        {
            Assert.DoesNotContain(forbidden, viewModel, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("ISocketSession", Read("app/Nx.Shell/Services/ConversationHistorySessionService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void SessionServiceMapsThroughTheCapabilityPolicy()
    {
        Assert.Contains("ChannelHistoryPagingPolicy.Allows(", Read("app/Nx.Shell/Services/ConversationHistorySessionService.cs"), StringComparison.Ordinal);
        Assert.Contains("AcceptsHistoryPaging(", Read("ui/Nx.UI.Core/Channels/ChannelHistoryPagingPolicy.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TimelineStripBindsToTheHistoryViewModel()
    {
        string view = Read("ui/Nx.UI.Components/Views/ConversationTimelineView.axaml");

        Assert.Contains("History.LoadOlderCommand", view, StringComparison.Ordinal);
        Assert.Contains("History.IsVisible", view, StringComparison.Ordinal);
    }
}
