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
/// Caps the size of the <c>WorkspaceViewModel</c> facade so extracted concerns cannot grow back, and keeps the
/// extracted collaborators small and free of back-references to the facade.
/// </summary>
public sealed partial class WorkspaceViewModelStructureTests
{
    // measured at 645cfcf + prompt 64 changes; lower these when you extract more, never raise them.
    private const int MeasuredTotalLines = 5558;
    private const int MeasuredObservableProperties = 119;
    private const int MeasuredRelayCommands = 100;

    private static readonly Dictionary<string, int> s_measuredFileLines = new(StringComparer.Ordinal)
    {
        ["WorkspaceViewModel.Avatars.cs"] = 31,
        ["WorkspaceViewModel.Composer.cs"] = 704,
        ["WorkspaceViewModel.Connection.cs"] = 75,
        ["WorkspaceViewModel.Contacts.cs"] = 308,
        ["WorkspaceViewModel.Details.cs"] = 1033,
        ["WorkspaceViewModel.Modals.cs"] = 281,
        ["WorkspaceViewModel.Omnichannel.cs"] = 648,
        ["WorkspaceViewModel.PhotoViewer.cs"] = 188,
        ["WorkspaceViewModel.RoomModals.cs"] = 453,
        ["WorkspaceViewModel.Sidebar.cs"] = 277,
        ["WorkspaceViewModel.Timeline.cs"] = 395,
        ["WorkspaceViewModel.cs"] = 1165,
    };

    private static readonly string[] s_collaboratorFiles =
    [
        "QuickReplyLibraryViewModel.cs",
        "AddRoomMembersModalViewModel.cs",
    ];

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "WorkspaceViewModel",
        "RoomStateCache",
        "IUIDispatcher",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
    ];

    private static string WorkspaceFolder
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");

    [Fact]
    public void WorkspaceViewModel_StaysWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] files = Directory.GetFiles(WorkspaceFolder, "WorkspaceViewModel*.cs");
        string[] names = [.. files.Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
        string[] expected = [.. s_measuredFileLines.Keys.Order(StringComparer.Ordinal)];
        if (!names.SequenceEqual(expected, StringComparer.Ordinal))
        {
            violations.Add($"WorkspaceViewModel*.cs set changed: [{string.Join(", ", names)}]");
        }

        int total = 0;
        int properties = 0;
        int commands = 0;
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            int lines = text.Count(c => c == '\n');
            total += lines;
            properties += ObservablePropertyAttribute().Count(text);
            commands += RelayCommandAttribute().Count(text);
            string name = Path.GetFileName(file);
            if (s_measuredFileLines.TryGetValue(name, out int cap) && lines > cap)
            {
                violations.Add($"{name}: {lines} lines > {cap}");
            }
        }

        if (total > MeasuredTotalLines)
        {
            violations.Add($"total lines {total} > {MeasuredTotalLines}");
        }

        if (properties > MeasuredObservableProperties)
        {
            violations.Add($"[ObservableProperty] {properties} > {MeasuredObservableProperties}");
        }

        if (commands > MeasuredRelayCommands)
        {
            violations.Add($"[RelayCommand] {commands} > {MeasuredRelayCommands}");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void WorkspaceCollaborators_AreSmallAndDoNotReachBack()
    {
        List<string> violations = [];
        foreach (string name in s_collaboratorFiles)
        {
            string path = Path.Combine(WorkspaceFolder, name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing");
                continue;
            }

            string text = File.ReadAllText(path);
            int lines = text.Count(c => c == '\n');
            if (lines > 400)
            {
                violations.Add($"{name}: {lines} lines > 400");
            }

            foreach (string forbidden in s_forbiddenInCollaborators)
            {
                if (text.Contains(forbidden, StringComparison.Ordinal))
                {
                    violations.Add($"{name}: contains '{forbidden}'");
                }
            }

            // One constructor parameter plus the field that stores it; nothing else may be session-typed.
            int sessions = SessionType().Count(text);
            if (sessions > 2)
            {
                violations.Add($"{name}: {sessions} IWorkspaceSession occurrences (> 2)");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void WorkspaceViewModel_ConstructsEachCollaboratorInTheConstructor()
    {
        List<string> violations = [];
        string facade = File.ReadAllText(Path.Combine(WorkspaceFolder, "WorkspaceViewModel.cs"));
        if (!facade.Contains("this.QuickReplyLibrary = new", StringComparison.Ordinal)
            && !facade.Contains("QuickReplyLibrary = new", StringComparison.Ordinal))
        {
            violations.Add("QuickReplyLibrary is not constructed in WorkspaceViewModel.cs");
        }

        if (!facade.Contains("AddMembersModal = new", StringComparison.Ordinal))
        {
            violations.Add("AddMembersModal is not constructed in WorkspaceViewModel.cs");
        }

        string[] movedMembers = ["QuickReplySearchQuery", "IsAddMembersOpen", "_allAddCandidates"];
        foreach (string file in Directory.GetFiles(WorkspaceFolder, "WorkspaceViewModel*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (string member in movedMembers)
            {
                if (text.Contains(member, StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetFileName(file)} still contains moved member '{member}'");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [GeneratedRegex(@"\[ObservableProperty\]")]
    private static partial Regex ObservablePropertyAttribute();

    [GeneratedRegex(@"\[RelayCommand")]
    private static partial Regex RelayCommandAttribute();

    [GeneratedRegex(@"\bIWorkspaceSession\b")]
    private static partial Regex SessionType();
}
