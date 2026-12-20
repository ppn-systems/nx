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
/// Keeps <c>SettingsViewModel</c> and <c>ContactsViewModel</c> single files with bounded commands and properties, and their
/// extracted collaborators free of back-references to the facades. File-based on purpose: the architecture project does not reference
/// <c>Nx.UI.ViewModels</c>.
/// </summary>
public sealed partial class SettingsAndContactsViewModelStructureTests
{
    private const int SettingsRelayCommands = 13;
    private const int SettingsObservableProperties = 39;
    private const int ContactsRelayCommands = 1;
    private const int ContactsObservableProperties = 2;

    private static readonly string[] s_settingsCollaboratorFiles =
    [
        "SettingsStorageViewModel.cs",
        "PasswordChangeViewModel.cs",
    ];

    private static readonly string[] s_contactsCollaboratorFiles =
    [
        "FriendsListViewModel.cs",
        "JoinedGroupsViewModel.cs",
        "ContactRequestsViewModel.cs",
        "ContactAvatarSource.cs",
        "ContactLabelLookup.cs",
    ];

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
    public void SettingsViewModel_IsASingleFileWithBoundedMembers()
        => AssertFacadeIsSingleFileWithBoundedMembers(
            SettingsFolder,
            "SettingsViewModel",
            SettingsRelayCommands,
            SettingsObservableProperties);

    [Fact]
    public void ContactsViewModel_IsASingleFileWithBoundedMembers()
        => AssertFacadeIsSingleFileWithBoundedMembers(
            WorkspaceFolder,
            "ContactsViewModel",
            ContactsRelayCommands,
            ContactsObservableProperties);

    [Fact]
    public void SettingsAndContactsCollaborators_DoNotReachBack()
    {
        List<string> violations = [];
        AppendCollaboratorViolations(SettingsFolder, s_settingsCollaboratorFiles, violations);
        AppendCollaboratorViolations(WorkspaceFolder, s_contactsCollaboratorFiles, violations);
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
        Assert.Contains("FoldedQuery.Create(", groups, StringComparison.Ordinal);
        Assert.DoesNotContain("VietnameseTextFolder.ContainsFolded(", groups, StringComparison.Ordinal);
        Assert.DoesNotContain("VietnameseTextFolder.Fold(", facade, StringComparison.Ordinal);
        Assert.DoesNotContain("VietnameseTextFolder.ContainsFolded(", facade, StringComparison.Ordinal);
    }

    private static void AssertFacadeIsSingleFileWithBoundedMembers(string folder, string typeName, int maxCommands, int maxProperties)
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
        int commands = RelayCommandAttribute().Count(text);
        if (commands > maxCommands)
        {
            violations.Add($"{facadeFile}: {commands} [RelayCommand] members exceeds the allowed {maxCommands}.");
        }

        int properties = ObservablePropertyAttribute().Count(text);
        if (properties > maxProperties)
        {
            violations.Add($"{facadeFile}: {properties} [ObservableProperty] members exceeds the allowed {maxProperties}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static void AppendCollaboratorViolations(string folder, string[] files, List<string> violations)
    {
        foreach (string name in files)
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing.");
                continue;
            }

            string text = File.ReadAllText(path);
            foreach (string token in s_forbiddenInCollaborators.Where(t => text.Contains(t, StringComparison.Ordinal)))
            {
                violations.Add($"{name}: contains forbidden token '{token}'.");
            }
        }
    }

    [GeneratedRegex(@"\[RelayCommand\b")]
    private static partial Regex RelayCommandAttribute();

    [GeneratedRegex(@"\[ObservableProperty\]")]
    private static partial Regex ObservablePropertyAttribute();
}
