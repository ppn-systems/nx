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
/// The detail of an audit row holds ids and no text (D17), which a string written by hand cannot promise. Every detail is
/// built with <c>AuditDetailJson</c>, so no C# string under <c>server/</c> holds a JSON object. A JSON literal inside an
/// SQL text, which the database reads, starts with a quote of SQL and is not one of these.
/// </summary>
public sealed partial class AuditDetailGuardTests
{
    [Fact]
    public void NoServerString_HoldsJson_ThatCouldBeAnAuditDetail()
    {
        List<string> wrong = [];
        foreach (string file in RepositoryLayout.SourceFiles("server"))
        {
            wrong.AddRange(Found(File.ReadAllText(file)).Select(found => $"{RepositoryLayout.Relative(file)}: {found}"));
        }

        Assert.True(
            wrong.Count == 0,
            "JSON is written by hand. Build the detail of an audit row with AuditDetailJson and the names of AuditDetailKeys: " +
            "in the <Feature>AuditDetail of the service, or in StoreAuditDetail when a store builds it.\n" + string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("""detailJson: string.Concat("{\"proxyId\":\"", id, "\"}"),""")]
    [InlineData("""$"{{\"kind\":{(int)kind}}}" """)]
    [InlineData("""$"{{\"{AuditDetailKeys.Kind}\":1}}" """)]
    [InlineData("""x ? "{\"closed\":1}" : null""")]
    [InlineData(""""
        => """{"via":"operatorAddOwner"}""";
        """")]
    [InlineData(""""
        $$"""{"{{AuditDetailKeys.Count}}":{{count}}}"""
        """")]
    [InlineData("""@"{""count"":1}" """)]
    [InlineData("""DetailJson = "[]",""")]
    public void TheReader_FindsJsonWrittenByHand(string code)
        => Assert.NotEmpty(Found(code));

    [Theory]
    [InlineData("""PayloadJson { get; init; } = "{}";""")]
    [InlineData("""SET result = '{"status":"expired"}'::jsonb""")]
    [InlineData("""int start = body.IndexOf("{{", index, StringComparison.Ordinal);""")]
    [InlineData("""    /// <summary>Such as <c>{"count":1}</c>.</summary>""")]
    [InlineData("""detailJson: StoreAuditDetail.EgressProxy(proxyId),""")]
    public void TheReader_LeavesOtherCode(string code)
        => Assert.Empty(Found(code));

    private static IEnumerable<string> Found(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        string written = string.Join('\n', code.Split('\n').Where(static line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return JsonPattern().Matches(written).Concat(LiteralDetailPattern().Matches(written)).Select(static match => match.Value.Trim());
    }

    // A brace that opens an object with a key: escaped in a plain string, or as it stands in a raw or verbatim one.
    [GeneratedRegex("""(?<!')(\{\{?\\"|\{\s*""?(\w+|\{\{[\w.]+\}\})""?\s*:)[^\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex JsonPattern();

    [GeneratedRegex("""\b[dD]etailJson\s*[:=]\s*[$@]*"[^\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralDetailPattern();
}
