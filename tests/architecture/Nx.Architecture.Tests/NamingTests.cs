// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that the word Organization is always spelled out (never shortened) in identifiers, file names, SQL objects, keys, variables, comments and docs.</summary>
public sealed partial class NamingTests
{
    // Gate regex: matches the three-letter abbreviation as a word, a camel/snake segment or a prefix, but not real words such as "organization" or "forget".
    private static readonly Regex s_abbreviation = Abbreviation();

    private static readonly string[] s_skippedDirectories = [".git", ".vs", "bin", "obj", "node_modules", "artifacts", "TestResults"];

    private static readonly string[] s_binaryExtensions = [".png", ".ico", ".dll", ".pdb", ".woff", ".woff2", ".jpg", ".jpeg", ".gif", ".zip", ".snk"];

    // Every entry needs a reason. Do not grow this list silently.
    private static readonly (string PathPrefixOrExact, string? LineContains)[] s_allowed =
    [
        // Immutable history of past execution prompts.
        ("docs/execution/", null),
        // Applied migrations are checksum-guarded (SqlMigrationRunner) and must never be edited; 0016 spells the old names to rename them.
        ("server/Nx.Infrastructure/Migrations/Scripts/0001_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0002_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0003_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0004_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0005_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0006_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0007_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0008_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0009_", null),
        ("server/Nx.Infrastructure/Migrations/Scripts/0016_", null),
        // This file contains the gate regex.
        ("tests/architecture/Nx.Architecture.Tests/NamingTests.cs", null),
        // Third-party and standards text (proper names, not abbreviations of Organization).
        ("LICENSE", "apache.org"),
        ("nuget.config", "nuget.org"),
        ("scripts/check-windows-imports.cs", "nuget.org"),
        ("docs/deploy/secrets-and-variables.md", "nuget.org"),
        ("tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs", "nuget.org"),
        ("tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs", "NuGetOrg"),
        ("deploy/docker/", "org.opencontainers"),
        ("ui/Nx.UI.Core/Resources/", "w3.org"),
        ("wasm/Nx.Web/wwwroot/img/", "w3.org"),
        ("wasm/Nx.Web/wwwroot/brands/", "w3.org"),
        ("brands/", "w3.org"),
        ("installer/msi/Package.wxs", "wixtoolset.org"),
        ("tests/app/Nx.UI.Tests/Updates/InstallUseCaseTests.cs", "wixtoolset.org"),
        // The public registry service the deploy asks for the server's country (a domain name, not an abbreviation).
        ("deploy/resolve-server-country.sh", "rdap.org"),
        ("tests/deploy/server-country.test.sh", "rdap.org"),
        ("docs/deploy/secrets-and-variables.md", "rdap.org"),
        // Tests that must name the frozen migration file and its baseline policy names.
        ("tests/server/Nx.Application.Tests/Persistence/Migrations/BaselineSchemaMigrationTests.cs", "0007_org_unit_auto_groups"),
        ("tests/server/Nx.Application.Tests/Persistence/Migrations/BaselineSchemaMigrationTests.cs", "nx_{table}_org_isolation"),
        ("tests/server/Nx.Application.Tests/Persistence/Migrations/SqlMigrationRunnerHistoryIntegrationTests.cs", "0007_org_unit_auto_groups"),
        ("tests/server/Nx.Application.Tests/Identity/Organizations/OrganizationUnitStoreIntegrationTests.cs", "0007_org_unit_auto_groups"),
        // The migration test seeds a database at version 0007 and therefore uses the frozen object names.
        ("tests/server/Nx.Application.Tests/Persistence/Migrations/OrganizationRenameMigrationIntegrationTests.cs", null),
    ];

    [Fact]
    public void NoOrgAbbreviation_AnywhereInTheRepository()
    {
        List<string> hits = [];
        foreach (string file in EnumerateFiles(RepositoryLayout.Root))
        {
            string relative = RepositoryLayout.Relative(file);
            if (IsBinary(relative))
            {
                continue;
            }

            int lineNumber = 0;
            foreach (string line in File.ReadLines(file))
            {
                lineNumber++;
                if (s_abbreviation.IsMatch(line) && !IsAllowed(relative, line))
                {
                    hits.Add($"{relative}:{lineNumber}: {line.Trim()}");
                }
            }
        }

        Assert.True(hits.Count == 0, $"The word Organization must be spelled out ({hits.Count} line(s)):\n" + string.Join('\n', hits.Take(50)));
    }

    [Fact]
    public void NoFileOrFolderNameContainsOrgAbbreviation()
    {
        List<string> hits = [];
        foreach (string file in EnumerateFiles(RepositoryLayout.Root))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.StartsWith("docs/execution/", StringComparison.Ordinal)
                || relative.StartsWith("server/Nx.Infrastructure/Migrations/Scripts/000", StringComparison.Ordinal)
                || relative.StartsWith("server/Nx.Infrastructure/Migrations/Scripts/0016_", StringComparison.Ordinal))
            {
                continue;
            }

            if (relative.Split('/').Any(static segment => s_abbreviation.IsMatch(segment)))
            {
                hits.Add(relative);
            }
        }

        Assert.True(hits.Count == 0, $"Path names must spell out Organization ({hits.Count}):\n" + string.Join('\n', hits.Take(50)));
    }

    [GeneratedRegex(@"(?<![A-Za-z])orgs?(?![a-z])|(?<![A-Za-z])org[ab](?![a-z])|Orgs?(?![a-z])|(?<![A-Za-z])ORGS?(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex Abbreviation();

    private static bool IsBinary(string relative)
        => s_binaryExtensions.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase);

    private static bool IsAllowed(string relative, string line)
    {
        foreach ((string prefixOrExact, string? lineContains) in s_allowed)
        {
            bool pathMatches = prefixOrExact.EndsWith('/') || prefixOrExact.EndsWith('_')
                ? relative.StartsWith(prefixOrExact, StringComparison.Ordinal)
                : string.Equals(relative, prefixOrExact, StringComparison.Ordinal);
            if (pathMatches && (lineContains is null || line.Contains(lineContains, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            yield return file;
        }

        foreach (string sub in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(sub);
            if (s_skippedDirectories.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            foreach (string file in EnumerateFiles(sub))
            {
                yield return file;
            }
        }
    }
}
