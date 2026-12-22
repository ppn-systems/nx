// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that the .NET platform packages stay on the major of the target framework and that Dependabot skips their majors.</summary>
public sealed partial class PlatformPackageMajorTests
{
    private static readonly string[] s_patterns =
    [
        "Microsoft.Extensions.*",
        "Microsoft.AspNetCore.*",
        "Microsoft.Data.Sqlite*",
        "System.Security.Cryptography.ProtectedData",
        "Npgsql",
    ];

    [Fact]
    public void PlatformPackages_CentralVersions_MatchTargetFrameworkMajor()
    {
        Match framework = TargetFrameworkRegex().Match(Read("Directory.Build.props"));
        Assert.True(framework.Success, "Directory.Build.props has no net<major>.0 target framework.");
        int expected = int.Parse(framework.Groups["major"].Value, CultureInfo.InvariantCulture);

        List<(string Id, string Version)> matched =
        [
            .. XDocument.Parse(Read("Directory.Packages.props"))
                .Descendants("PackageVersion")
                .Select(static element => (Id: (string?)element.Attribute("Include") ?? string.Empty, Version: (string?)element.Attribute("Version") ?? string.Empty))
                .Where(static package => s_patterns.Any(pattern => Matches(package.Id, pattern))),
        ];

        Assert.NotEmpty(matched);
        Assert.Contains(matched, static package => package.Id == "Npgsql");

        List<string> offending =
        [
            .. matched
                .Where(package => package.Version.Split('.')[0] != expected.ToString(CultureInfo.InvariantCulture))
                .Select(static package => $"{package.Id} {package.Version}"),
        ];

        Assert.True(offending.Count == 0, $"Packages not on major {expected}: {string.Join(", ", offending)}");
    }

    [Fact]
    public void Dependabot_NugetEntry_IgnoresPlatformMajors()
    {
        const string Marker = "package-ecosystem:";
        string text = Read(".github/dependabot.yml");
        int start = text.IndexOf(Marker + " \"nuget\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "dependabot.yml has no nuget entry.");
        int end = text.IndexOf(Marker, start + Marker.Length, StringComparison.Ordinal);
        string entry = end < 0 ? text[start..] : text[start..end];

        foreach (string pattern in s_patterns)
        {
            string item = $"- dependency-name: \"{pattern}\"\n        update-types: [\"version-update:semver-major\"]\n";
            Assert.Contains(item, entry, StringComparison.Ordinal);
        }
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    private static bool Matches(string id, string pattern)
        => pattern.EndsWith('*')
            ? id.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
            : string.Equals(id, pattern, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@">net(?<major>\d+)\.0<")]
    private static partial Regex TargetFrameworkRegex();
}
