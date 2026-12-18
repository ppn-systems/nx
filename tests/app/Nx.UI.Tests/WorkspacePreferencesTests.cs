// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

public sealed class WorkspacePreferencesTests
{
    [Fact]
    public void Defaults_MatchTheFieldDefaultsOfTheFacade()
    {
        WorkspacePreferences prefs = new();

        Assert.True(prefs.AutoRestoreDrafts);
        Assert.True(prefs.SendReadReceipts);
        Assert.True(prefs.SendTypingIndicator);
        Assert.True(prefs.AutoPreloadMediaOnSync);
        Assert.False(prefs.SuggestClipboardLinks);
        Assert.True(prefs.EnableMentionSuggestions);
        Assert.True(prefs.EnableQuickReplySuggestions);
        Assert.True(prefs.EnableEmojiShortcuts);
    }

    [Fact]
    public void From_CopiesTheEightFlags()
    {
        UserPreferences source = new()
        {
            AutoRestoreDrafts = false,
            SendReadReceipts = false,
            SendTypingIndicator = false,
            AutoPreloadMediaOnSync = false,
            SuggestClipboardLinks = true,
            EnableMentionSuggestions = false,
            EnableQuickReplySuggestions = false,
            EnableEmojiShortcuts = false,
        };

        WorkspacePreferences prefs = WorkspacePreferences.From(source);

        Assert.False(prefs.AutoRestoreDrafts);
        Assert.False(prefs.SendReadReceipts);
        Assert.False(prefs.SendTypingIndicator);
        Assert.False(prefs.AutoPreloadMediaOnSync);
        Assert.True(prefs.SuggestClipboardLinks);
        Assert.False(prefs.EnableMentionSuggestions);
        Assert.False(prefs.EnableQuickReplySuggestions);
        Assert.False(prefs.EnableEmojiShortcuts);
    }
}
