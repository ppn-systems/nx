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
/// Caps the size of <c>SettingsViewModel</c> and <c>ContactsViewModel</c> and keeps their extracted collaborators small
/// and free of back-references to the facades. File-based on purpose: the architecture project does not reference
/// <c>Nx.UI.ViewModels</c>.
/// </summary>
public sealed partial class SettingsAndContactsViewModelStructureTests
{
    // Measured after prompt 200 (lines counted as '\n'); lower these when you extract more, never raise them.
    private const int SettingsLines = 664;
    private const int SettingsRelayCommands = 13;
    private const int SettingsObservableProperties = 39;
    private const int ContactsLines = 226;
    private const int ContactsRelayCommands = 1;
    private const int ContactsObservableProperties = 2;

    private static readonly Dictionary<string, int> s_settingsCollaboratorLines = new(StringComparer.Ordinal)
    {
        ["SettingsStorageViewModel.cs"] = 143,
        ["PasswordChangeViewModel.cs"] = 133,
    };

    private static readonly Dictionary<string, int> s_contactsCollaboratorLines = new(StringComparer.Ordinal)
    {
        ["FriendsListViewModel.cs"] = 448,
        ["JoinedGroupsViewModel.cs"] = 186,
        ["ContactRequestsViewModel.cs"] = 232,
        ["ContactAvatarSource.cs"] = 23,
        ["ContactLabelLookup.cs"] = 104,
    };

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "SettingsViewModel",
        "ContactsViewModel",
        "WorkspaceViewModel",
        "AppShellViewModel",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
        "ILogger",
        "SynchronizationContext",
        "File.",
        "Directory.",
    ];

    private static string SettingsFolder
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Settings");

    private static string WorkspaceFolder
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");

    [Fact]
    public void SettingsViewModel_StaysWithinMeasuredBudget()
        => AssertFacadeWithinBudget(
            SettingsFolder,
            "SettingsViewModel",
            SettingsLines,
            SettingsRelayCommands,
            SettingsObservableProperties);

    [Fact]
    public void ContactsViewModel_StaysWithinMeasuredBudget()
        => AssertFacadeWithinBudget(
            WorkspaceFolder,
            "ContactsViewModel",
            ContactsLines,
            ContactsRelayCommands,
            ContactsObservableProperties);

    [Fact]
    public void SettingsAndContactsCollaborators_AreSmallAndDoNotReachBack()
    {
        List<string> violations = [];
        AppendCollaboratorViolations(SettingsFolder, s_settingsCollaboratorLines, violations);
        AppendCollaboratorViolations(WorkspaceFolder, s_contactsCollaboratorLines, violations);
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ContactsFriendsSearch_StaysFoldedInOneProjection()
    {
        string friends = File.ReadAllText(Path.Combine(WorkspaceFolder, "FriendsListViewModel.cs"));
        string groups = File.ReadAllText(Path.Combine(WorkspaceFolder, "JoinedGroupsViewModel.cs"));
        string facade = File.ReadAllText(Path.Combine(WorkspaceFolder, "ContactsViewModel.cs"));

        Assert.Contains("VietnameseTextFolder.Fold(", friends, StringComparison.Ordinal);
        Assert.Contains("StringComparison.Ordinal", friends, StringComparison.Ordinal);
        Assert.Contains("VietnameseTextFolder.ContainsFolded(", groups, StringComparison.Ordinal);
        Assert.DoesNotContain("VietnameseTextFolder.Fold(", facade, StringComparison.Ordinal);
        Assert.DoesNotContain("VietnameseTextFolder.ContainsFolded(", facade, StringComparison.Ordinal);
    }

    private static void AssertFacadeWithinBudget(string folder, string typeName, int maxLines, int maxCommands, int maxProperties)
    {
        List<string> violations = [];
        string facadeFile = typeName + ".cs";
        string[] partials = [.. Directory.GetFiles(folder, typeName + "*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
        if (!partials.SequenceEqual([facadeFile]))
        {
            violations.Add($"Expected only {facadeFile}, found: {string.Join(", ", partials)}; extract into a collaborator instead of adding a partial.");
        }

        string text = File.ReadAllText(Path.Combine(folder, facadeFile));
        int lines = CountLines(text);
        if (lines > maxLines)
        {
            violations.Add($"{facadeFile}: {lines} lines exceeds the pinned {maxLines}.");
        }

        int commands = RelayCommandAttribute().Count(text);
        if (commands > maxCommands)
        {
            violations.Add($"{facadeFile}: {commands} [RelayCommand] members exceeds the pinned {maxCommands}.");
        }

        int properties = ObservablePropertyAttribute().Count(text);
        if (properties > maxProperties)
        {
            violations.Add($"{facadeFile}: {properties} [ObservableProperty] members exceeds the pinned {maxProperties}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static void AppendCollaboratorViolations(string folder, Dictionary<string, int> caps, List<string> violations)
    {
        foreach ((string name, int cap) in caps)
        {
            string path = Path.Combine(folder, name);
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
        }
    }

    private static int CountLines(string text) => text.Count(c => c == '\n');

    [GeneratedRegex(@"\[RelayCommand\b")]
    private static partial Regex RelayCommandAttribute();

    [GeneratedRegex(@"\[ObservableProperty\]")]
    private static partial Regex ObservablePropertyAttribute();
}
