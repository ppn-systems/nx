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
/// An exception's message and stack trace can hold phone numbers, ids, message text or a URL with a token, so no satellite log
/// call takes one. The tree is scanned (not reflected) because not every satellite assembly is referenced here.
/// </summary>
public sealed partial class SatelliteLogExceptionTests
{
    [Fact]
    public void Satellites_LogCalls_NeverTakeAnException()
    {
        List<string> violations = [];
        int declarations = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites"), "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
            {
                continue;
            }

            string content = File.ReadAllText(file);
            MatchCollection matches = DeclarationRegex().Matches(content);
            declarations += matches.Count;
            if (matches.Count != AttributeRegex().Count(content))
            {
                violations.Add($"{relative} (a [LoggerMessage] method this test cannot parse)");
            }

            violations.AddRange(matches
                .Where(static m => ExceptionParameterRegex().IsMatch(m.Groups["parameters"].Value))
                .Select(m => $"{relative} ({m.Groups["name"].Value} takes an exception; pass the error type)"));

            // Direct calls and LoggerMessage.Define delegates both accept an exception, so satellites use neither.
            if (DirectCallRegex().IsMatch(content))
            {
                violations.Add($"{relative} (direct logger call or LoggerMessage.Define)");
            }

            if (content.Contains("CA1873", StringComparison.Ordinal))
            {
                violations.Add($"{relative} (CA1873 suppression)");
            }
        }

        Assert.True(declarations > 0, "No [LoggerMessage] declarations found under satellites/; the scan is broken.");
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [GeneratedRegex(@"\[LoggerMessage\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex AttributeRegex();

    [GeneratedRegex(@"\[LoggerMessage\s*\(.*?\bpartial\s+void\s+(?<name>\w+)\s*\((?<parameters>[^)]*)\)\s*;", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex DeclarationRegex();

    [GeneratedRegex(@"Exception\??\s+@?\w", RegexOptions.CultureInvariant)]
    private static partial Regex ExceptionParameterRegex();

    [GeneratedRegex(@"\.Log(Trace|Debug|Information|Warning|Error|Critical)?\s*(<[^>]*>)?\(|\bLoggerMessage\s*\.\s*Define", RegexOptions.CultureInvariant)]
    private static partial Regex DirectCallRegex();
}
