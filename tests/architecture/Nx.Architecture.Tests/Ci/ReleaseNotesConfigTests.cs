// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Ci;

/// <summary>
/// release-drafter leaves a variable it does not know in the text as it is written, and its variable names change with
/// its major version: a configuration for one major and a workflow that pins another gives notes full of names.
/// </summary>
public sealed partial class ReleaseNotesConfigTests
{
    /// <summary>The variables of release-drafter 8 (README of the pinned commit) that a configuration here may use.</summary>
    private static readonly HashSet<string> s_known = new(StringComparer.Ordinal)
    {
        "$CHANGES", "$CONTRIBUTORS", "$NEW_CONTRIBUTORS", "$PREVIOUS_TAG", "$REPOSITORY", "$OWNER", "$RESOLVED_TAG",
        "$RESOLVED_VERSION", "$TITLE", "$CHANGE_TITLE", "$CHANGE_REFERENCE", "$CHANGE_AUTHORS", "$CHANGE_AUTHOR",
        "$CHANGE_URL", "$PR_NUMBER", "$PR_NUMBERS", "$GROUP", "$FIRST_FROM", "$LAST_TO",
    };

    [GeneratedRegex(@"\$[A-Z][A-Z_]*")]
    private static partial Regex Variable();

    [GeneratedRegex(@"uses:\s*release-drafter/release-drafter@\S+[ \t]*#[ \t]*v(\d+)\.")]
    private static partial Regex PinnedMajor();

    [Fact]
    public void TheConfigurationUsesOnlyVariablesOfTheMajorThatIsPinned()
    {
        string[] majors = [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github", "workflows"), "*.yml")
            .SelectMany(path => PinnedMajor().Matches(File.ReadAllText(path)))
            .Select(pin => pin.Groups[1].Value)];

        Assert.NotEmpty(majors);
        Assert.All(majors, major => Assert.Equal("8", major));
        Assert.Empty(Unknown(File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "release-drafter.yml"))));
    }

    [Fact]
    public void TheVariableScanFindsAnUnknownName()
        => Assert.Equal(["$AUTHORS"], Unknown("# $IGNORED in a comment\nchange-template: '- $CHANGE_TITLE $AUTHORS'"));

    private static List<string> Unknown(string configuration)
        => [.. configuration.Split('\n')
            .Where(line => !line.TrimStart().StartsWith("# ", StringComparison.Ordinal))
            .SelectMany(line => Variable().Matches(line).Select(match => match.Value))
            .Where(name => !s_known.Contains(name))];
}
