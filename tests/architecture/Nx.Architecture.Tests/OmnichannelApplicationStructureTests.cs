// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Enforces that no server type name carries the <c>Omni</c> prefix.</summary>
public sealed partial class OmnichannelApplicationStructureTests
{
    [Fact]
    public void ServerTypes_DoNotCarryTheOmniPrefix()
    {
        string[] assemblyNames = ["Nx.Abstractions", "Nx.Domain", "Nx.Application", "Nx.Infrastructure", "Nx.Handlers", "Nx.Host"];
        List<string> violations = [];
        int checkedCount = 0;

        foreach (string assemblyName in assemblyNames)
        {
            Assembly assembly = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == assemblyName).Assembly;
            foreach (Type type in assembly.GetTypes())
            {
                checkedCount++;
                if (OmniPrefix().IsMatch(type.Name))
                {
                    violations.Add(type.FullName ?? type.Name);
                }
            }
        }

        Assert.True(checkedCount > 200, $"Expected to check more than 200 types, checked {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Server types must not carry the Omni prefix:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [GeneratedRegex(@"^I?Omni[A-Z]")]
    private static partial Regex OmniPrefix();
}
