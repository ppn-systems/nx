// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>
/// The status and reason words of a connector command's result are constants of <c>ConnectorCommandStatuses</c> and
/// <c>ConnectorCommandReasons</c>: a connector writes them and the host compares them in another process, so a word typed
/// twice can differ without any error.
/// </summary>
public sealed partial class ConnectorCommandWordGuardTests
{
    private const string Commands = "satellites/Nx.Connector.Zalo/Commands/";
    private const string Relay = "server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs";

    [Fact]
    public void WritersAndTheRelay_NameEveryWord()
    {
        string[] satellites = [.. Sources("satellites")];
        string[] commands = [.. satellites.Where(static f => f.StartsWith(Commands, StringComparison.Ordinal))];
        string[] statements = [.. Sources("server/Nx.Infrastructure").Where(static f => Path.GetFileName(f).Contains("Sql", StringComparison.Ordinal))];

        List<string> violations = [.. commands.SelectMany(f => WriterLiterals(Read(f)).Select(word => $"{f}: {word}"))];
        violations.AddRange(satellites.SelectMany(f => CallLiterals(Read(f)).Select(word => $"{f}: {word}")));
        violations.AddRange(RelayLiterals(Read(Relay)).Select(word => $"{Relay}: {word}"));
        violations.AddRange(statements.SelectMany(f => SqlLiterals(Read(f)).Select(word => $"{f}: {word}")));

        Assert.Contains(commands, static f => f.EndsWith("ZaloLoginCommandHandler.cs", StringComparison.Ordinal));
        Assert.Contains(statements, static f => f.EndsWith("ConnectorCommandSql.cs", StringComparison.Ordinal));
        Assert.True(violations.Count == 0, "Use a constant of ConnectorCommandStatuses or ConnectorCommandReasons: " + string.Join(", ", violations.Distinct()));
    }

    [Theory]
    [InlineData("await this.FinishAsync(command, state, \"brand_new\", null);", "brand_new")]
    [InlineData("ZaloFriendOutcome.Blocked => \"held\",", "held")]
    public void WriterScan_FindsALiteralWord(string source, string expected)
        => Assert.Equal([expected], WriterLiterals(source));

    [Theory]
    [InlineData("ConnectorCommandResultPayload.Failed(\"gone\", id)", "gone")]
    [InlineData("new FriendCommandResultPayload(ok ? Status(x) : \"gone\")", "gone")]
    [InlineData("FriendCommandResultPayload.Of(status) with { ErrorCode = \"gone\" }", "gone")]
    public void CallScan_FindsALiteralWord(string source, string expected)
        => Assert.Equal([expected], CallLiterals(source));

    [Theory]
    [InlineData("\"gone\" => QrLoginFailure.None,", "gone")]
    [InlineData("ConnectorCommandReasons.Stopped or \"gone\" => x,", "gone")]
    [InlineData("if (status == \"gone\")", "gone")]
    public void RelayScan_FindsALiteralWord(string source, string expected)
        => Assert.Equal([expected], RelayLiterals(source));

    [Theory]
    [InlineData("SET result = '{\"status\":\"gone\"}'::jsonb", "gone")]
    [InlineData("SET result = jsonb_build_object('status', 'gone')", "gone")]
    public void SqlScan_FindsALiteralWord(string source, string expected)
        => Assert.Equal([expected], SqlLiterals(source));

    private static IEnumerable<string> Sources(string folder)
        => RepositoryLayout.SourceFiles(Path.Combine(RepositoryLayout.Root, folder))
            .Select(RepositoryLayout.Relative)
            .Order(StringComparer.Ordinal);

    private static string Read(string file) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, file));

    // A command handler holds no lower-case word of its own. What it stores as the state of an account is not a command word.
    private static IEnumerable<string> WriterLiterals(string source)
        => Words(WordRegex(), AccountStateCallRegex().Replace(CommentRegex().Replace(source, string.Empty), string.Empty));

    // The string literals between the parentheses of a result, and the ones set on one afterwards, in any satellite file.
    private static IEnumerable<string> CallLiterals(string source)
    {
        foreach (string word in Words(AssignmentRegex(), source))
        {
            yield return word;
        }

        foreach (Match call in ResultCallRegex().Matches(source))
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

    private static IEnumerable<string> RelayLiterals(string source) => Words(ComparisonRegex(), source);

    private static IEnumerable<string> SqlLiterals(string source) => Words(SqlStatusRegex(), source);

    private static IEnumerable<string> Words(Regex regex, string source)
        => regex.Matches(source).Select(static m => m.Groups["code"].Value);

    [GeneratedRegex(@"""(?<code>[a-z]+(?:_[a-z]+)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"//[^\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"SetChannelAccountStateAsync\([^;]*;", RegexOptions.CultureInvariant)]
    private static partial Regex AccountStateCallRegex();

    [GeneratedRegex(@"\b(?:ConnectorCommandResultPayload|FriendCommandResultPayload)(?:\.(?:Of|Failed))?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex ResultCallRegex();

    [GeneratedRegex(@"\b(?:Status|Reason|ErrorCode)\s*=\s*""(?<code>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentRegex();

    [GeneratedRegex(@"""(?<code>(?:[^""\\]|\\.)*)""|[()]", RegexOptions.CultureInvariant)]
    private static partial Regex ArgumentTokenRegex();

    // A switch arm, an or-pattern or a comparison with a word.
    [GeneratedRegex(@"""(?<code>[A-Za-z_]+)""(?=\s*(?:=>|or\b))|(?:\bor|\bis|==|!=)\s*""(?<code>[A-Za-z_]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex ComparisonRegex();

    [GeneratedRegex(@"(?:""status""\s*:\s*""|'status'\s*,\s*')(?<code>[a-z_]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SqlStatusRegex();
}
