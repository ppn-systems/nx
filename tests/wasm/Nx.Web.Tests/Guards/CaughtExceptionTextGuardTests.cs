// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// Which text a caught exception gets is decided by <c>ScreenErrors.ForException</c> alone: a <c>catch</c> block that
/// names the network text itself would tell a refused member to check the network.
/// </summary>
public sealed partial class CaughtExceptionTextGuardTests
{
    [Fact]
    public void NoCatchBlockUnderWasm_PicksTheNetworkTextItself()
    {
        int catches = 0;
        List<string> offenders = [];
        foreach (string file in PortalAssets.WasmSourceFiles())
        {
            foreach (string block in CatchBlocks(File.ReadAllText(file)))
            {
                catches++;
                if (NetworkText().IsMatch(block))
                {
                    offenders.Add(Path.GetFileName(file));
                }
            }
        }

        Assert.True(catches > 0, "the scan found no catch block");
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("try { } catch (Exception ex) when (F(ex)) { if (x) { } this.ErrorKey = ScreenErrors.Network; }")]
    [InlineData("try { } catch { return this.Fail(\"Error_Network\"); }")]
    [InlineData("try { } catch (Exception ex) when (ex is not { InnerException: OutOfMemoryException }) { k = ScreenErrors.Network; }")]
    public void Scan_FindsAViolation(string? source)
        => Assert.Contains(CatchBlocks(source), static block => NetworkText().IsMatch(block));

    [Fact]
    public void Scan_IgnoresTheNetworkTextOutsideACatch()
        => Assert.DoesNotContain(
            CatchBlocks("if (client is null) { key = ScreenErrors.Network; } try { } catch (Exception ex) { key = ScreenErrors.ForException(ex); }"),
            static block => NetworkText().IsMatch(block));

    // The body of every catch clause, by brace matching from the first brace after the declaration and the filter, whose
    // own braces (a property pattern) sit inside their parentheses.
    private static IEnumerable<string> CatchBlocks(string? source)
    {
        source ??= string.Empty;
        foreach (Match match in CatchClause().Matches(source))
        {
            int start = source.IndexOf('{', SkipParenthesized(source, match.Index + "catch".Length));
            int depth = 0;
            for (int i = start; i >= 0 && i < source.Length; i++)
            {
                depth += source[i] == '{' ? 1 : source[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    yield return source[start..(i + 1)];
                    break;
                }
            }
        }
    }

    // Skips an optional "(declaration)" and an optional "when (filter)" and returns the index after them.
    private static int SkipParenthesized(string source, int index)
    {
        for (int i = index; i < source.Length; i++)
        {
            if (char.IsWhiteSpace(source[i]))
            {
                continue;
            }

            if (string.CompareOrdinal(source, i, "when", 0, 4) == 0)
            {
                i += 3;
                continue;
            }

            if (source[i] != '(')
            {
                return i;
            }

            for (int depth = 0; i < source.Length; i++)
            {
                depth += source[i] == '(' ? 1 : source[i] == ')' ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }
        }

        return source.Length;
    }

    [GeneratedRegex(@"\bcatch\b\s*[({]")]
    private static partial Regex CatchClause();

    [GeneratedRegex(@"ScreenErrors\.Network\b|""Error_Network""")]
    private static partial Regex NetworkText();
}
