// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps per-file line-count budgets, pins and caps out of the architecture tests. Design is enforced structurally
/// (forbidden references, dependency direction, required types, interface segregation, no new partials), never by size.
/// </summary>
public sealed partial class NoLineBudgetTests
{
    // Idiom patterns are assembled from pieces so this file never matches its own scan.
    private const string BudgetIdioms =
        "==\\s*'\\\\" + "n'\\)"
        + "|\\.Read" + "Lines\\([^)]*\\)\\.Cou" + "nt\\(\\)"
        + "|\\bMax" + "Lines\\b"
        + "|\\bCount" + "Lines\\b"
        + "|ReadAll" + "Lines\\([^)]*\\)\\.Len" + "gth"
        + "|Split\\('\\\\" + "n'\\)\\.Len" + "gth"
        + "|lin" + "es\\s*(<=|>)\\s*\\w+"
        + "|exceeds the " + "pinned"
        + "|StaysWithin\\w*Bud" + "get|Measured" + "Budget"
        + "|Boilerplate" + "Allow" + "ance";

    private const string CommentIdioms = "lin" + "es counted as|lower " + "these";

    private static string ArchitectureFolder
        => Path.Combine(RepositoryLayout.Root, "tests", "architecture", "Nx.Architecture.Tests");

    [Fact]
    public void ArchitectureTests_ContainNoLineCountBudget()
    {
        List<string> hits = ScanFolder(BudgetIdiom(), commentsOnly: false);
        Assert.True(
            hits.Count == 0,
            $"Architecture tests must not pin, cap or measure file line counts; assert structure instead:{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void ArchitectureTests_ContainNoMeasuredOrPinnedLineComments()
    {
        List<string> hits = ScanFolder(CommentIdiom(), commentsOnly: true);
        Assert.True(
            hits.Count == 0,
            $"Architecture tests must not carry measured-size or lower-these comments:{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void LineBudgetScan_FlagsASyntheticOffender()
    {
        string offender = "int lines = x.Count(c => c == '\\n'); if (lines > cap)";
        Assert.NotEmpty(Scan(offender, BudgetIdiom(), commentsOnly: false));

        string comment = "// Measured after prompt 1 (lines counted as newline); lower these, never raise them.";
        Assert.NotEmpty(Scan(comment, CommentIdiom(), commentsOnly: true));

        Assert.NotEmpty(Scan("int n = File.ReadAllLines(path).Length;", BudgetIdiom(), commentsOnly: false));
        Assert.NotEmpty(Scan("int n = text.Split('\\n').Length;", BudgetIdiom(), commentsOnly: false));
        Assert.NotEmpty(Scan("int n = CountLines(text);", BudgetIdiom(), commentsOnly: false));
        Assert.Empty(Scan("int count = items.Length;", BudgetIdiom(), commentsOnly: false));
    }

    private static List<string> ScanFolder(Regex idiom, bool commentsOnly)
    {
        List<string> hits = [];
        int scanned = 0;
        foreach (string file in Directory.EnumerateFiles(ArchitectureFolder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(file), nameof(NoLineBudgetTests) + ".cs", StringComparison.Ordinal))
            {
                continue;
            }

            scanned++;
            foreach (int line in Scan(File.ReadAllText(file), idiom, commentsOnly))
            {
                hits.Add($"{relative}:{line}");
            }
        }

        Assert.True(scanned > 10, $"Expected to scan more than 10 architecture test files, scanned {scanned}.");
        return hits;
    }

    private static List<int> Scan(string text, Regex idiom, bool commentsOnly)
    {
        List<int> hits = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string current = lines[i];
            if (commentsOnly && !current.TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (idiom.IsMatch(current))
            {
                hits.Add(i + 1);
            }
        }

        return hits;
    }

    [GeneratedRegex(BudgetIdioms, RegexOptions.CultureInvariant)]
    private static partial Regex BudgetIdiom();

    [GeneratedRegex(CommentIdioms, RegexOptions.CultureInvariant)]
    private static partial Regex CommentIdiom();
}
