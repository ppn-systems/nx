// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Caps the size of <c>AppShellViewModel</c> and keeps its extracted collaborators small and free of back-references to the
/// facade. File-based on purpose: the architecture project does not reference <c>Nx.UI.ViewModels</c>.
/// </summary>
public sealed partial class AppShellViewModelStructureTests
{
    // Measured after prompt 196 (lines counted as '\n'); lower these when you extract more, never raise them.
    private const int FacadeLines = 747;
    private const int FacadeRelayCommands = 12;
    private const int FacadeObservableProperties = 7;

    private static readonly Dictionary<string, int> s_collaboratorLines = new(StringComparer.Ordinal)
    {
        ["PrivacyGateCoordinator.cs"] = 257,
        ["NotificationToastViewModel.cs"] = 97,
        ["ScreenshotAttachmentFactory.cs"] = 62,
        ["WorkspaceScopeRegistry.cs"] = 181,
        ["ShellPreferencesApplier.cs"] = 88,
        ["ProfileModalFactory.cs"] = 31,
    };

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "AppShellViewModel",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
        "ILogger",
        "SynchronizationContext",
    ];

    private static string ShellFolder
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Shell");

    [Fact]
    public void AppShellViewModel_StaysWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] partials = [.. Directory.GetFiles(ShellFolder, "AppShellViewModel*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
        if (!partials.SequenceEqual(["AppShellViewModel.cs"]))
        {
            violations.Add($"Expected only AppShellViewModel.cs, found: {string.Join(", ", partials)}; extract into a collaborator instead of adding a partial.");
        }

        string text = File.ReadAllText(Path.Combine(ShellFolder, "AppShellViewModel.cs"));
        int lines = CountLines(text);
        if (lines > FacadeLines)
        {
            violations.Add($"AppShellViewModel.cs: {lines} lines exceeds the pinned {FacadeLines}.");
        }

        int commands = RelayCommandAttribute().Count(text);
        if (commands > FacadeRelayCommands)
        {
            violations.Add($"AppShellViewModel.cs: {commands} [RelayCommand] members exceeds the pinned {FacadeRelayCommands}.");
        }

        int properties = ObservablePropertyAttribute().Count(text);
        if (properties > FacadeObservableProperties)
        {
            violations.Add($"AppShellViewModel.cs: {properties} [ObservableProperty] members exceeds the pinned {FacadeObservableProperties}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ShellCollaborators_AreSmallAndDoNotReachBack()
    {
        List<string> violations = [];
        foreach ((string name, int cap) in s_collaboratorLines)
        {
            string path = Path.Combine(ShellFolder, name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing.");
                continue;
            }

            string text = File.ReadAllText(path);
            int lines = CountLines(text);
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }

            foreach (string token in s_forbiddenInCollaborators.Where(t => text.Contains(t, StringComparison.Ordinal)))
            {
                violations.Add($"{name}: contains forbidden token '{token}'.");
            }

            if (name != "ScreenshotAttachmentFactory.cs" && FileIo().IsMatch(text))
            {
                violations.Add($"{name}: performs file I/O; only ScreenshotAttachmentFactory may.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ShellViewModel_DoesNoFileIo()
    {
        string text = File.ReadAllText(Path.Combine(ShellFolder, "AppShellViewModel.cs"));
        Assert.False(FileIo().IsMatch(text), "AppShellViewModel.cs must not call File, Directory or Path; move I/O into a collaborator.");
    }

    private static int CountLines(string text) => text.Count(c => c == '\n');

    [GeneratedRegex(@"\[RelayCommand\b")]
    private static partial Regex RelayCommandAttribute();

    [GeneratedRegex(@"\[ObservableProperty\]")]
    private static partial Regex ObservablePropertyAttribute();

    [GeneratedRegex(@"\b(File|Directory|Path)\.")]
    private static partial Regex FileIo();
}
