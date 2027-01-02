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
/// SQL text that ends in <c>'::jsonb</c> is read by the database and is not one of these. <c>AuditDetailJson</c> hands out
/// its writer, so only the classes named <c>…AuditDetail</c>, whose methods name each value by its type, may use it, and
/// they name every key by a constant.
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

    [Fact]
    public void OnlyTheAuditDetailClasses_UseTheWriter_AndNameEveryKeyByAConstant()
    {
        List<string> wrong = [];
        foreach (string file in RepositoryLayout.SourceFiles("server"))
        {
            string written = WithoutComments(File.ReadAllText(file));
            string name = Path.GetFileNameWithoutExtension(file);
            if (name == "AuditDetailJson" || !written.Contains("AuditDetailJson", StringComparison.Ordinal))
            {
                continue;
            }

            if (!name.EndsWith("AuditDetail", StringComparison.Ordinal))
            {
                wrong.Add($"{RepositoryLayout.Relative(file)}: uses AuditDetailJson");
            }

            wrong.AddRange(LiteralKeyPattern().Matches(written).Select(match => $"{RepositoryLayout.Relative(file)}: {match.Value}"));
        }

        Assert.True(
            wrong.Count == 0,
            "AuditDetailJson writes whatever it is given. Call it only from a <Feature>AuditDetail class or StoreAuditDetail, " +
            "in a method that takes ids, numbers, dates, enums or fixed words, with the keys of AuditDetailKeys.\n" + string.Join('\n', wrong));
    }

    // A list of changed fields is written from AuditFieldName alone, whose every name the portal has a word for.
    [Fact]
    public void EveryListOfChangedFields_IsWrittenFromAuditFieldName()
    {
        List<string> wrong = [];
        int written = 0;
        int passed = 0;
        foreach (string file in RepositoryLayout.SourceFiles("server"))
        {
            string code = WithoutComments(File.ReadAllText(file));
            bool writes = code.Contains("AuditDetailJson", StringComparison.Ordinal);
            foreach (string line in code.Split('\n'))
            {
                // The one writer that takes the names as text: each of its callers is held to the rule in its place.
                bool passes = line.Contains("AuditDetail.MemberFields(", StringComparison.Ordinal);
                bool list = writes && line.Contains("AuditDetailKeys.Fields", StringComparison.Ordinal)
                    && !line.Contains("AuditDetailKeys.Fields, fieldNames)", StringComparison.Ordinal);
                passed += passes ? 1 : 0;
                written += list ? 1 : 0;
                if ((passes || list) && !line.Contains("AuditFieldName.NamesOf(", StringComparison.Ordinal))
                {
                    wrong.Add($"{RepositoryLayout.Relative(file)}: {line.Trim()}");
                }
            }
        }

        Assert.NotEqual(0, written);
        Assert.NotEqual(0, passed);
        Assert.True(
            wrong.Count == 0,
            "A list of changed fields takes AuditFieldName values: add the field to AuditFieldName (with its word in the portal) " +
            "and write AuditFieldName.NamesOf(fields).\n" + string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("""w.WriteString("name", value);""")]
    [InlineData("""w.WriteStartObject("before");""")]
    [InlineData("""AuditDetailJson.WriteWords(w, "fields", fields);""")]
    public void TheReader_FindsAKeyThatIsNoConstant(string code)
        => Assert.Matches(LiteralKeyPattern(), code);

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
    [InlineData("""string.Concat("{", "\"id\":", id, "}")""")]
    [InlineData("""$"'{{\"kind\":{kind}}}'" """)]
    public void TheReader_FindsJsonWrittenByHand(string code)
        => Assert.NotEmpty(Found(code));

    [Theory]
    [InlineData("""PayloadJson { get; init; } = "{}";""")]
    [InlineData("""SET result = '{"status":"expired"}'::jsonb""")]
    [InlineData(""""
        $$"""'{"{{AuditDetailKeys.Fields}}":["account"]}'::jsonb"""
        """")]
    [InlineData("""int start = body.IndexOf("{{", index, StringComparison.Ordinal);""")]
    [InlineData("""    /// <summary>Such as <c>{"count":1}</c>.</summary>""")]
    [InlineData("""detailJson: StoreAuditDetail.EgressProxy(proxyId),""")]
    public void TheReader_LeavesOtherCode(string code)
        => Assert.Empty(Found(code));

    private static IEnumerable<string> Found(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        string written = SqlJsonPattern().Replace(WithoutComments(code), string.Empty);
        return JsonPattern().Matches(written).Concat(LiteralDetailPattern().Matches(written)).Select(static match => match.Value.Trim());
    }

    private static string WithoutComments(string code)
        => string.Join('\n', code.Split('\n').Where(static line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    // A JSON literal of SQL, from its quote to its cast.
    [GeneratedRegex(@"'\{[^'\n]*\}'::jsonb", RegexOptions.CultureInvariant)]
    private static partial Regex SqlJsonPattern();

    // A brace that opens an object with a key, escaped in a plain string or as it stands in a raw or verbatim one; or the
    // escaped end of a key, for JSON put together from pieces.
    [GeneratedRegex("""(\{\{?\\"|\\":|\{\s*""?(\w+|\{\{[\w.]+\}\})""?\s*:)[^\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex JsonPattern();

    [GeneratedRegex("""\b[dD]etailJson\s*[:=]\s*[$@]*"[^\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralDetailPattern();

    // A key written as a string, where the writer or a helper of AuditDetailJson takes it.
    [GeneratedRegex("""(\.Write(String|Number|Boolean|Null|StartObject|StartArray)\(|\.Write(Words|Ids)\(\w+,)\s*[$@]*"[^\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralKeyPattern();
}
