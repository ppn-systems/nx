// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>The parts of the composer that stand on their own.</summary>
public sealed class ComposerPartsTests
{
    [Fact]
    public void Typing_AnotherRoom_StopsInTheRoomLeftBehind()
    {
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        List<(Guid Room, bool IsTyping)> sent = [];
        ComposerTypingSignal typing = new((room, isTyping) => sent.Add((room, isTyping)));

        typing.Update(first, true);
        typing.Update(second, true);
        typing.Stop();
        typing.Stop();

        Assert.Equal([(first, true), (first, false), (second, true), (second, false)], sent);
    }

    [Fact]
    public void Panels_OneAtATime_VisibleInTheCompactLayoutOnly()
    {
        bool compact = false;
        ComposerPanelsViewModel panels = new(() => compact);

        panels.ToggleMobileToolsCommand.Execute(null);
        Assert.False(panels.IsMobileToolsPanelVisible);

        compact = true;
        Assert.True(panels.IsMobileToolsPanelVisible);

        panels.ToggleMobileQuickRepliesCommand.Execute(null);
        Assert.True(panels.IsMobileQuickRepliesPanelVisible);
        Assert.False(panels.IsMobileToolsPanelVisible);
        Assert.False(panels.IsMobileStickerPanelVisible);
    }

    [Fact]
    public async Task ClipboardLink_Dismissed_IsNotOfferedAgain()
    {
        string text = "Xem";
        ClipboardLinkSuggestionViewModel link = new(
            () => Task.FromResult<string?>("https://example.com/a"),
            () => true,
            () => true,
            () => text,
            value => text = value);

        await link.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
        Assert.Equal("https://example.com/a", link.SuggestedClipboardLink);

        link.DismissSuggestedClipboardLinkCommand.Execute(null);
        await link.RefreshClipboardSuggestionAsync().ConfigureAwait(true);

        Assert.False(link.HasSuggestedClipboardLink);
        Assert.Equal("Xem", text);
    }

    [Fact]
    public void Formatting_WithoutASelection_WrapsOrPrefixesTheText_AndClears()
    {
        string text = "chào";
        int toolGridClosed = 0;
        ComposerFormattingViewModel formatting = new(() => text, value => text = value, () => toolGridClosed++);

        formatting.ToggleFormattingToolbarCommand.Execute(null);
        formatting.FormatBoldCommand.Execute(null);
        Assert.Equal("**chào**", text);

        formatting.FormatBulletListCommand.Execute(null);
        formatting.ClearFormattingCommand.Execute(null);

        Assert.Equal("- chào", text);
        Assert.True(formatting.IsFormattingToolbarOpen);
        Assert.Equal(1, toolGridClosed);
    }
}
