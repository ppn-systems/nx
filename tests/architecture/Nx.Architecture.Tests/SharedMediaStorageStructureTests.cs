// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural locks for the media storage panel: grouped tabs, single width source, client-only view-models.</summary>
public sealed class SharedMediaStorageStructureTests
{
    private static readonly string[] s_skippedDirectories = ["bin", "obj", "artifacts", "node_modules", "TestResults"];

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static IEnumerable<string> Files(string root, params string[] extensions)
        => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, root), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(seg => s_skippedDirectories.Contains(seg, StringComparer.Ordinal)));

    [Fact]
    public void DetailsView_HasNoFlatSharedMediaLists_AndBindsTheGroupedTabs()
    {
        string axaml = Read("ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml");
        foreach (string flat in new[] { "SharedMedia.PhotosVideos}", "SharedMedia.Files}", "SharedMedia.Links}" })
        {
            Assert.DoesNotContain("ItemsSource=\"{Binding " + flat + "\"", axaml, StringComparison.Ordinal);
        }

        foreach (string needle in new[] { "SharedMedia.PhotosVideosTab", "SharedMedia.FilesTab", "SharedMedia.LinksTab", "Groups", "MediaStoragePane" })
        {
            Assert.Contains(needle, axaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DetailsPaneWidth_HasASingleSource()
    {
        string code = Read("ui", "Nx.UI.Components", "Views", "WorkspaceView.axaml.cs");
        Assert.Contains("DetailsPaneWidths", code, StringComparison.Ordinal);
        Assert.DoesNotContain("= 292", code, StringComparison.Ordinal);

        string axaml = Read("ui", "Nx.UI.Components", "Views", "WorkspaceView.axaml");
        int host = axaml.IndexOf("x:Name=\"DetailsPaneHost\"", StringComparison.Ordinal);
        Assert.True(host >= 0);
        int end = axaml.IndexOf('>', host);
        Assert.DoesNotContain("Width=\"292\"", axaml[host..end], StringComparison.Ordinal);
    }

    [Fact]
    public void MediaStorageViewModels_AreClientOnly()
    {
        string[] names = ["SharedMediaTabViewModel.cs", "SharedMediaDateGroupViewModel.cs", "SharedMediaSenderOption.cs", "SharedMediaTimeOption.cs", "SharedMediaTimeRange.cs"];
        foreach (string name in names)
        {
            string text = Read("ui", "Nx.UI.ViewModels", "Workspace", name);
            foreach (string banned in new[] { "Nx.Contracts", "IWorkspaceSession", "Nx.Socket", "Avalonia" })
            {
                Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void RemovedMediaHeaderStrings_AreGoneEverywhere()
    {
        string[] removed = ["DetailsMedia" + "HeaderTitle", "DetailsFiles" + "HeaderTitle", "DetailsLinks" + "HeaderTitle"];
        IEnumerable<string> files = Files("ui", ".cs", ".axaml", ".resx").Concat(Files("tests", ".cs", ".axaml", ".resx"));
        List<string> hits = [.. files.Where(f => removed.Any(r => File.ReadAllText(f).Contains(r, StringComparison.Ordinal)))];
        Assert.Empty(hits);
    }

    [Fact]
    public void NewMediaStorageStrings_ExistInBothResxFiles()
    {
        string[] keys =
        [
            "DetailsMediaStorageHeaderTitle", "MediaStorageSearchFilesPlaceholder", "MediaStorageSearchLinksPlaceholder",
            "MediaStorageSenderFilterLabel", "MediaStorageSenderAllOption", "MediaStorageSenderYouOption",
            "MediaStorageTimeFilterLabel", "MediaStorageTimeAllOption", "MediaStorageTimeLast7DaysOption",
            "MediaStorageTimeLast30DaysOption", "MediaStorageTimeLast3MonthsOption", "MediaStorageNoMatchesText",
            "MediaStorageClearFiltersButton",
        ];
        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            string text = Read("ui", "Nx.UI.Core", "Resources", file);
            foreach (string key in keys)
            {
                Assert.Contains("<data name=\"" + key + "\"", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void DetailsDrawer_UsesTheSubPaneAsTheOnlyTabState()
    {
        string drawer = Read("ui", "Nx.UI.ViewModels", "Workspace", "DetailsDrawerViewModel.cs");
        Assert.Contains("IsMediaStorage", drawer, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedTab", drawer, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedTab", Read("ui", "Nx.UI.ViewModels", "Workspace", "SharedMediaTabViewModel.cs"), StringComparison.Ordinal);
    }
}
