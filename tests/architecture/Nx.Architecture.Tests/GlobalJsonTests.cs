// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// CI, releases and developers build with a .NET 10 SDK (D6). Without <c>global.json</c> the <c>dotnet</c> command takes
/// the highest SDK installed, and the hosted runners hold a newer one.
/// </summary>
public sealed partial class GlobalJsonTests
{
    [Fact]
    public void GlobalJsonAllowsAnyNet10SdkAndNoOther()
    {
        JsonElement sdk = Sdk();

        Assert.StartsWith("10.0.", sdk.GetProperty("version").GetString(), StringComparison.Ordinal);
        Assert.Equal("latestFeature", sdk.GetProperty("rollForward").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());
    }

    /// <summary>A second global.json below the root would win for the builds started in its folder.</summary>
    [Fact]
    public void OnlyTheRootHoldsAGlobalJson()
    {
        string[] folders = ["app", "brands", "contracts", "deploy", "installer", "satellites", "scripts", "server", "socket", "tests", "ui", "wasm"];

        Assert.Empty(folders.SelectMany(folder => Directory.EnumerateFiles(
            Path.Combine(RepositoryLayout.Root, folder), "global.json", SearchOption.AllDirectories)));
    }

    /// <summary>The images do not copy global.json: each holds one SDK, so its tag has to name the same major version.</summary>
    [Fact]
    public void EverySdkImageHasTheMajorVersionOfGlobalJson()
    {
        string major = Sdk().GetProperty("version").GetString()!.Split('.')[0];
        List<string> majors = [.. Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "deploy", "docker"), "*.Dockerfile")
            .SelectMany(path => SdkImage().Matches(File.ReadAllText(path)).Select(image => image.Groups["major"].Value))];

        Assert.NotEmpty(majors);
        Assert.All(majors, found => Assert.Equal(major, found));
    }

    /// <summary>The version is written once: no workflow or action names one of its own.</summary>
    [Fact]
    public void EveryWorkflowTakesTheSdkFromGlobalJson()
    {
        List<string> files = [.. Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github"), "*.yml", SearchOption.AllDirectories)];
        string text = string.Join('\n', files.SelectMany(File.ReadLines)
            .Where(line => !line.TrimStart().StartsWith('#')));

        int setups = SetupStep().Count(text);
        Assert.NotEqual(0, setups);
        Assert.Equal(setups, FileInput().Count(text));
        Assert.DoesNotContain("dotnet-version", text, StringComparison.Ordinal);
        Assert.DoesNotContain("new globaljson", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// SourceLink in the .NET 10 SDK rejects the 64-character commit ids of this repository. A build must not depend on
    /// a switch given on the command line, so the root props turn it off for every configuration and project.
    /// </summary>
    [Fact]
    public void EveryBuildTurnsSourceLinkOffByItself()
    {
        XElement property = Assert.Single(
            XDocument.Load(Path.Combine(RepositoryLayout.Root, "Directory.Build.props")).Descendants("EnableSourceLink"));

        Assert.Equal("false", property.Value);
        Assert.DoesNotContain(property.AncestorsAndSelf(), element => element.Attribute("Condition") is not null);
        // MSBuild reads only the nearest file of this name: one below the root has to import the one above it.
        AssertImportsTheOneAbove("contracts");
        AssertImportsTheOneAbove("tests");
    }

    private static void AssertImportsTheOneAbove(string folder)
        => Assert.Contains(
            XDocument.Load(Path.Combine(RepositoryLayout.Root, folder, "Directory.Build.props")).Descendants("Import"),
            import => import.Attribute("Project")!.Value.Contains("Directory.Build.props", StringComparison.Ordinal));

    /// <summary>A workflow that can build an older ref cannot count on that ref's props.</summary>
    [Fact]
    public void AWorkflowThatCanBuildAnOlderRefTurnsSourceLinkOffItself()
    {
        List<string> publishes = [.. Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github", "workflows"), "*.yml")
            .Select(File.ReadAllText)
            .Where(text => text.Contains("ref: ${{ inputs.", StringComparison.Ordinal))
            .SelectMany(text => text.Split('\n'))
            .Where(line => line.Contains("run: dotnet publish ", StringComparison.Ordinal))];

        Assert.NotEmpty(publishes);
        Assert.All(publishes, line => Assert.Contains("-p:EnableSourceLink=false", line, StringComparison.Ordinal));
    }

    private static JsonElement Sdk()
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryLayout.Root, "global.json")));
        return file.RootElement.GetProperty("sdk").Clone();
    }

    [GeneratedRegex(@"dotnet/sdk:(?<major>\d+)\.")]
    private static partial Regex SdkImage();

    [GeneratedRegex(@"uses:\s*actions/setup-dotnet@")]
    private static partial Regex SetupStep();

    [GeneratedRegex(@"global-json-file:\s*global\.json(?=\s|$)")]
    private static partial Regex FileInput();
}
