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
/// A connector records a failed send only with a constant of <c>OutboundFailureCodes</c>, and every constant has a row in the
/// table that turns it into what the agent can do (pinned by <c>OutboundFailureReasonsTests</c>). A code typed as a literal
/// would reach the column without a row.
/// </summary>
public sealed partial class OutboundFailureCodeGuardTests
{
    [Fact]
    public void OutboundPaths_NameEveryFailureCode()
    {
        string satellites = Path.Combine(RepositoryLayout.Root, "satellites");
        string[] files = [.. Directory.EnumerateFiles(satellites, "*.cs", SearchOption.AllDirectories)
            .Select(RepositoryLayout.Relative)
            .Where(static f => !f.Contains("/bin/", StringComparison.Ordinal) && !f.Contains("/obj/", StringComparison.Ordinal))
            .Where(static f => f.Contains("/Outbound/", StringComparison.Ordinal) || f.EndsWith("GraphErrorMap.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
        string sql = "server/Nx.Infrastructure/Persistence/Omnichannel/OutboundJobSql.cs";

        List<string> violations = [.. files.Append(sql)
            .SelectMany(f => Literals(File.ReadAllText(Path.Combine(RepositoryLayout.Root, f))).Select(code => $"{f}: {code}"))];

        Assert.Contains(files, static f => f.EndsWith("MessengerGraphErrorMap.cs", StringComparison.Ordinal));
        Assert.Contains(files, static f => f.EndsWith("ZaloMessageSender.cs", StringComparison.Ordinal));
        Assert.True(violations.Count == 0, "Use a constant of OutboundFailureCodes: " + string.Join(", ", violations));
    }

    [Theory]
    [InlineData("await ledger.FailAsync(organizationId, job, \"brand_new_code\", false, ct);", "brand_new_code")]
    [InlineData("SET state = 4, last_error = 'gone'", "gone")]
    public void Scan_FindsALiteralCode(string source, string expected)
        => Assert.Equal([expected], Literals(source));

    private static IEnumerable<string> Literals(string source)
        => LiteralRegex().Matches(source).Select(static m => m.Groups["code"].Value);

    // A snake_case string literal, or a literal written to last_error in SQL.
    [GeneratedRegex(@"(?:""(?<code>[a-z]+(?:_[a-z]+)+)""|last_error = '(?<code>[a-z_]+)')", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralRegex();
}
