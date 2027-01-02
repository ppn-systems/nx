// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>
/// A connector records a failed send only with a constant of <c>OutboundFailureCodes</c>, and every constant has a row in the
/// table that turns it into what the agent can do (pinned by <c>OutboundFailureReasonsTests</c>). A code typed as a literal
/// would reach the column without a row. The codes are shared by every platform, so no value names one (D15).
/// </summary>
public sealed partial class OutboundFailureCodeGuardTests
{
    [Fact]
    public void OutboundPaths_NameEveryFailureCode()
    {
        string satellites = Path.Combine(RepositoryLayout.Root, "satellites");
        string[] files = [.. RepositoryLayout.SourceFiles(satellites)
            .Select(RepositoryLayout.Relative)
            .Where(static f => f.Contains("/Outbound/", StringComparison.Ordinal) || f.EndsWith("GraphErrorMap.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
        string sql = "server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/OutboundJobSql.cs";

        List<string> violations = [.. files.Append(sql)
            .SelectMany(f => Literals(File.ReadAllText(Path.Combine(RepositoryLayout.Root, f))).Select(code => $"{f}: {code}"))];
        // Every satellite file, whatever the folder: any literal handed to a statement that records a failure.
        violations.AddRange(RepositoryLayout.SourceFiles(satellites)
            .Select(RepositoryLayout.Relative)
            .SelectMany(f => CallLiterals(File.ReadAllText(Path.Combine(RepositoryLayout.Root, f))).Select(code => $"{f}: {code}")));

        Assert.Contains(files, static f => f.EndsWith("MessengerGraphErrorMap.cs", StringComparison.Ordinal));
        Assert.Contains(files, static f => f.EndsWith("ZaloMessageSender.cs", StringComparison.Ordinal));
        Assert.True(violations.Count == 0, "Use a constant of OutboundFailureCodes: " + string.Join(", ", violations));
    }

    [Fact]
    public void FailureCodes_NameNoPlatform()
    {
        string[] codes = [.. typeof(OutboundFailureCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!)];

        // A new platform adds its name to the pattern.
        Assert.All(Enum.GetNames<ChannelKind>(), static kind => Assert.Matches(PlatformName(), kind));
        Assert.Matches(PlatformName(), "zalo_code");
        Assert.NotEmpty(codes);
        Assert.DoesNotContain(codes, code => PlatformName().IsMatch(code));
    }

    [Theory]
    [InlineData("await ledger.FailAsync(organizationId, job, \"brand_new_code\", false, ct);", "brand_new_code")]
    [InlineData("SET state = 4, last_error = 'gone'", "gone")]
    public void Scan_FindsALiteralCode(string source, string expected)
        => Assert.Equal([expected], Literals(source));

    [Theory]
    [InlineData("await ledger.FailAsync(organizationId, job, \"timeout\", false, ct);", "timeout")]
    [InlineData("await ledger.RefuseUntilAsync(organizationId, job, reason ?? \"http429\", At(job), ct);", "http429")]
    [InlineData("await jobs.FailStaleOutboundJobsAsync(organizationId, id, Claim(), Send(), \"gone\", ct);", "gone")]
    [InlineData("OutboundTakeBack takeBack = new(claim, send, 4) { InactiveReason = \"gone\" };", "gone")]
    public void CallScan_FindsAnyLiteral(string source, string expected)
        => Assert.Equal([expected], CallLiterals(source));

    // The reason set on a take-back, and the string literals between the parentheses of each failure-recording call, nested calls included.
    private static IEnumerable<string> CallLiterals(string source)
    {
        foreach (Match reason in InactiveReasonRegex().Matches(source))
        {
            yield return reason.Groups["code"].Value;
        }

        foreach (Match call in FailureCallRegex().Matches(source))
        {
            int depth = 1;
            foreach (Match token in ArgumentTokenRegex().Matches(source, call.Index + call.Length))
            {
                depth += token.Value == "(" ? 1 : token.Value == ")" ? -1 : 0;
                if (token.Groups["code"].Success)
                {
                    yield return token.Groups["code"].Value;
                }

                if (depth == 0)
                {
                    break;
                }
            }
        }
    }

    [GeneratedRegex(@"\b(?:FailAsync|RefuseUntilAsync|Fail\w*OutboundJobs?\w*)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex FailureCallRegex();

    [GeneratedRegex(@"\bInactiveReason\s*=\s*""(?<code>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex InactiveReasonRegex();

    [GeneratedRegex(@"""(?<code>(?:[^""\\]|\\.)*)""|[()]", RegexOptions.CultureInvariant)]
    private static partial Regex ArgumentTokenRegex();

    private static IEnumerable<string> Literals(string source)
        => LiteralRegex().Matches(source).Select(static m => m.Groups["code"].Value);

    [GeneratedRegex("zalo|messenger|facebook", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlatformName();

    // A snake_case string literal, or a literal written to last_error in SQL.
    [GeneratedRegex(@"(?:""(?<code>[a-z]+(?:_[a-z]+)+)""|last_error = '(?<code>[a-z_]+)')", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralRegex();
}
