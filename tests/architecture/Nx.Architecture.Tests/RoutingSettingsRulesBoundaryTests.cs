// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the routing-settings admin rules in the pure Domain policy and out of the application service.</summary>
public sealed partial class RoutingSettingsRulesBoundaryTests
{
    [GeneratedRegex(@"(?m)^\s*(?:(?:public|private|internal|protected|static)\s+)+[\w<>\[\],?.]+\s+(?:Validate|IsValid)\s*\([^)]*\b(?:RoutingSettings|SetRoutingSettingsCommand)\b")]
    private static partial Regex RuleMethodDeclaration();

    [GeneratedRegex(@"\bconst\s+int\s+(?:MaxAgents|MaxWorkingDays|MaxWeight|MaxEscalationMinutes|MaxEscalationAgents)\b")]
    private static partial Regex LimitConstantDeclaration();

    [Fact]
    public void RoutingSettingsRules_AreDeclaredOnlyInDomain()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        string sep = Path.DirectorySeparatorChar.ToString();
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) || file.Contains($"{sep}bin{sep}", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.False(
                RuleMethodDeclaration().IsMatch(text),
                $"{RepositoryLayout.Relative(file)} declares a routing-settings rule method; it belongs in RoutingSettingsRules.");

            if (file.Contains($"{sep}Routing{sep}", StringComparison.Ordinal))
            {
                Assert.False(
                    LimitConstantDeclaration().IsMatch(text),
                    $"{RepositoryLayout.Relative(file)} declares a routing-settings limit; it belongs in RoutingSettingsRules.");
            }
        }
    }
}
