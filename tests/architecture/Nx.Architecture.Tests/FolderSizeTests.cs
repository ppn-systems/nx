// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>A folder holds one feature: when it outgrows the limit, its files are split into folders by feature.</summary>
public sealed class FolderSizeTests
{
    private const int Limit = 25;

    /// <summary>
    /// Folders over the limit, with the number of files they hold. A number matches its folder, only goes down, and leaves the
    /// list when its folder is within the limit. A new entry needs the owner's reason.
    /// </summary>
    private static readonly Dictionary<string, int> s_allowed = new(StringComparer.Ordinal)
    {
        // The packets of one feature and one direction: the folder is their namespace, and the golden wire files name it.
        ["contracts/Nx.Contracts.Identity/StaffRecords"] = 29,
        ["contracts/Nx.Contracts.Identity/StaffRecords/C2S"] = 31,
    };

    [Fact]
    public void NoFolder_HoldsMoreSourceFilesThanTheLimit()
    {
        List<string> problems = Problems(SourceFiles(), s_allowed);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void TheCheck_SeesACrowdedFolder_AGrownOne_AndAStaleEntry()
    {
        string[] files =
        [
            .. Enumerable.Range(0, Limit + 1).Select(static i => $"ui/A/Crowded/F{i}.cs"),
            .. Enumerable.Range(0, Limit).Select(static i => $"ui/A/Full/F{i}.axaml"),
            .. Enumerable.Range(0, Limit).Select(static i => $"ui/A/Full/F{i}.axaml.cs"),
        ];

        _ = Assert.Single(Problems(files, []));
        Assert.Equal([], Problems(files, new() { ["ui/A/Crowded"] = Limit + 1 }));
        _ = Assert.Single(Problems(files, new() { ["ui/A/Crowded"] = Limit + 2 }));
        Assert.Equal(2, Problems(files, new() { ["ui/A/Full"] = Limit }).Count);
    }

    private static List<string> Problems(IReadOnlyCollection<string> files, Dictionary<string, int> allowed)
    {
        // A view and its code-behind are one thing to a reader, and count once.
        HashSet<string> all = new(files, StringComparer.Ordinal);
        Dictionary<string, int> sizes = files
            .Where(file => !all.Contains(file[..^3]))
            .GroupBy(static file => file[..file.LastIndexOf('/')], StringComparer.Ordinal)
            .ToDictionary(static folder => folder.Key, static folder => folder.Count(), StringComparer.Ordinal);

        return
        [
            .. sizes.Where(folder => folder.Value > allowed.GetValueOrDefault(folder.Key, Limit))
                .Select(folder => $"{folder.Key} holds {folder.Value} source files, more than {allowed.GetValueOrDefault(folder.Key, Limit)}: split it into folders by feature.")
                .Order(StringComparer.Ordinal),
            .. allowed.Where(entry => sizes.GetValueOrDefault(entry.Key) < entry.Value || entry.Value <= Limit)
                .Select(entry => $"{entry.Key} holds {sizes.GetValueOrDefault(entry.Key)} source files, not {entry.Value}: lower or remove its entry in this test."),
        ];
    }

    private static string[] SourceFiles()
        => [.. CommittableFiles.All().Where(static file => file.Contains('/', StringComparison.Ordinal)
            && !file.StartsWith("docs/", StringComparison.Ordinal)
            && (file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".razor", StringComparison.Ordinal) || file.EndsWith(".axaml", StringComparison.Ordinal)))];
}
