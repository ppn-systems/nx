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
/// Keeps the agent availability client collaborator stateless and the view model inside the view-model layer without
/// growing the pinned facades. File-based on purpose: the architecture project does not reference the app projects.
/// </summary>
public sealed partial class AgentAvailabilityStructureTests
{
    // Measured after prompt 209 (lines counted as '\n'); lower these when you shrink, never raise them.
    private const int SessionServiceLines = 62;
    private const int ViewModelLines = 451;

    private static readonly string[] s_forbiddenInViewModel =
    [
        "Nx.Socket",
        "Avalonia",
        "Dispatcher.UIThread",
        "WorkspaceViewModel",
        "System.Reflection",
        "Task.Run",
    ];

    private static string ServiceFile
        => Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services", "AgentAvailabilitySessionService.cs");

    private static string ViewModelFile
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace", "AgentAvailabilityViewModel.cs");

    [Fact]
    public void SessionService_StaysSmallAndStateless()
    {
        string text = File.ReadAllText(ServiceFile);
        List<string> violations = [];
        int lines = CountLines(text);
        if (lines > SessionServiceLines)
        {
            violations.Add($"AgentAvailabilitySessionService.cs: {lines} lines exceeds the pinned {SessionServiceLines}.");
        }

        if (StaticMutableField().IsMatch(text))
        {
            violations.Add("AgentAvailabilitySessionService.cs declares a static mutable field.");
        }

        if (text.Contains("SocketWorkspaceSession", StringComparison.Ordinal))
        {
            violations.Add("AgentAvailabilitySessionService.cs mentions SocketWorkspaceSession.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ViewModel_StaysInsideTheViewModelLayer()
    {
        string text = File.ReadAllText(ViewModelFile);
        List<string> violations = [];
        int lines = CountLines(text);
        if (lines > ViewModelLines)
        {
            violations.Add($"AgentAvailabilityViewModel.cs: {lines} lines exceeds the pinned {ViewModelLines}.");
        }

        foreach (string token in s_forbiddenInViewModel.Where(t => text.Contains(t, StringComparison.Ordinal)))
        {
            violations.Add($"AgentAvailabilityViewModel.cs contains forbidden '{token}'.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Facade_DoesNotGrowForAgentAvailability()
    {
        string services = Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services");
        string[] offenders = [.. Directory.GetFiles(services, "SocketWorkspaceSession*.cs")
            .Where(f => File.ReadAllText(f).Contains("SubscribeAgentAvailabilityChanged", StringComparison.Ordinal))
            .Select(Path.GetFileName).OfType<string>()];
        Assert.True(offenders.Length == 0, $"Subscription must not live in the facade: {string.Join(", ", offenders)}");

        string workspace = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels");
        string[] declaring = [.. Directory.GetFiles(workspace, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => AgentStatusDeclaration().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName).OfType<string>()];
        Assert.Equal(["WorkspaceViewModel.cs"], declaring);
        _ = Assert.Single(AgentStatusDeclaration().Matches(File.ReadAllText(Path.Combine(workspace, "Workspace", "WorkspaceViewModel.cs"))));
    }

    private static int CountLines(string text) => text.Count(c => c == '\n');

    [GeneratedRegex(@"\bstatic\s+(?!readonly\b)(?!class\b)(?!partial\b)[\w<>\[\]?, ]+\s+_?\w+\s*(=|;)")]
    private static partial Regex StaticMutableField();

    [GeneratedRegex(@"\bAgentAvailabilityViewModel\s+AgentStatus\b")]
    private static partial Regex AgentStatusDeclaration();
}
