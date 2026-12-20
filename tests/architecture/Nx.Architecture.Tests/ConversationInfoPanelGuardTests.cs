// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural locks for the conversation-info panel: removed scope/chip/bell surfaces stay removed, the disappearing modal reuses the modal pattern.</summary>
public sealed class ConversationInfoPanelGuardTests
{
    private static readonly string[] s_skippedDirectories = ["bin", "obj", "artifacts", "node_modules", "TestResults"];

    private static string UiPath(params string[] parts) => Path.Combine([RepositoryLayout.Root, "ui", .. parts]);

    private static IEnumerable<string> UiFiles(params string[] extensions)
        => Directory.EnumerateFiles(UiPath(), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(seg => s_skippedDirectories.Contains(seg, StringComparer.Ordinal)));

    private static List<string> FilesContaining(IEnumerable<string> files, params string[] needles)
        => [.. files.Where(f =>
        {
            string text = File.ReadAllText(f);
            return needles.Any(n => text.Contains(n, StringComparison.Ordinal));
        })];

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public void InChatSearch_HasNoScopeSurface()
    {
        List<string> offenders = FilesContaining(UiFiles(".cs", ".axaml"), "SearchScope", "IsAllChatsScope", "IsThisChatScope");
        Assert.True(offenders.Count == 0, "Scope surface reintroduced in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void RemovedStrings_AreGoneEverywhere()
    {
        List<string> offenders = FilesContaining(UiFiles(".cs", ".axaml", ".resx"), "SearchScopeThisChat", "SearchScopeAllChats", "QuickActionNotifyLabel");
        Assert.True(offenders.Count == 0, "Removed strings reappeared in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void DisappearingChips_AreGone()
    {
        List<string> offenders = FilesContaining(UiFiles(".cs", ".axaml"), "SetDisappearingCommand");
        Assert.True(offenders.Count == 0, "Chip command reappeared in: " + string.Join(", ", offenders));

        string details = File.ReadAllText(UiPath("Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));
        Assert.DoesNotContain("<x:Int32>86400</x:Int32>", details, StringComparison.Ordinal);
    }

    [Fact]
    public void NotifyLevelButton_IsNotInTheQuickActionRow()
    {
        string details = File.ReadAllText(UiPath("Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));
        int start = details.IndexOf("Quick Actions Bar (Search", StringComparison.Ordinal);
        Assert.True(start >= 0, "Quick Actions Bar comment not found.");
        int end = details.IndexOf("</WrapPanel>", start, StringComparison.Ordinal);
        Assert.True(end > start, "Quick Actions Bar WrapPanel end not found.");
        string bar = details[start..end];
        Assert.DoesNotContain("NotifyLevel.OpenCommand", bar, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(bar, "Nx.Icon.Bell}"));
        Assert.Equal(1, CountOf(bar, "Nx.Icon.BellOff}"));
        Assert.Contains("NotifyLevel.OpenCommand", details, StringComparison.Ordinal);
    }

    [Fact]
    public void DisappearingModal_ReusesTheModalPattern()
    {
        System.Reflection.Assembly assembly = typeof(Nx.UI.ViewModels.Workspace.RoomDisappearingViewModel).Assembly;
        Type? vm = assembly.GetType("Nx.UI.ViewModels.Workspace.RoomDisappearingViewModel");
        Assert.NotNull(vm);
        bool isObservable = false;
        for (Type? t = vm.BaseType; t is not null; t = t.BaseType)
        {
            isObservable |= t.Name == "ObservableObject";
        }

        Assert.True(isObservable, "RoomDisappearingViewModel must derive from ObservableObject.");
        foreach (string name in new[] { "OpenCommand", "CloseCommand", "ConfirmCommand" })
        {
            Assert.NotNull(vm.GetProperty(name));
        }

        string workspace = File.ReadAllText(UiPath("Nx.UI.Components", "Views", "WorkspaceView.axaml"));
        Assert.Contains("RoomDisappearingModalView", workspace, StringComparison.Ordinal);
        Assert.True(File.Exists(UiPath("Nx.UI.Components", "Views", "RoomDisappearingModalView.axaml")));
    }
}
