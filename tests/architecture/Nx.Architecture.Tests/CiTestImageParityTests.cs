// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The container images the tests start are the ones CI pulls, with retries, before it runs them. An image missing
/// from <c>ci.yml</c> is still pulled by Testcontainers, but once, so one refusal by the registry fails the job.
/// </summary>
public sealed partial class CiTestImageParityTests
{
    [Fact]
    public void CiPullsExactlyTheImagesTheTestsStart()
    {
        string tests = Path.Combine(RepositoryLayout.Root, "tests");
        SortedSet<string> started = new(
            Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
                .SelectMany(static file => StartedImages(File.ReadAllText(file))),
            StringComparer.Ordinal);
        SortedSet<string> pulled = new(
            PulledImages(File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "ci.yml"))),
            StringComparer.Ordinal);

        Assert.NotEmpty(started);
        Assert.True(
            started.SetEquals(pulled),
            $"Set the shards' `images` in .github/workflows/ci.yml to what their tests start.{Environment.NewLine}Tests start: {string.Join(' ', started)}{Environment.NewLine}CI pulls: {string.Join(' ', pulled)}");
    }

    [Fact]
    public void Scanner_FindsBothWaysAnImageIsNamed()
    {
        // Assembled from pieces so this file does not match its own scan.
        string source = "builder.With" + "Image(\"a/b:1\"); private const string Im" + "age = \"c:2-alpine\"; builder.With" + "Image(image);";
        Assert.Equal(["a/b:1", "c:2-alpine"], StartedImages(source));
        Assert.Equal(["a:1", "b:2", "a:1"], PulledImages("  images: a:1 b:2\n  run: x $IMAGES\n  images: a:1\n"));
    }

    private static IEnumerable<string> StartedImages(string source)
        => StartedImage().Matches(source).Select(static m => m.Groups["image"].Value);

    private static IEnumerable<string> PulledImages(string workflow)
        => PulledImageList().Matches(workflow)
            .SelectMany(static m => m.Groups["images"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    [GeneratedRegex(@"(?:WithImage\(|\bImage = )""(?<image>[^""\s]+:[^""\s]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex StartedImage();

    [GeneratedRegex(@"^ +images: (?<images>.+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex PulledImageList();
}
