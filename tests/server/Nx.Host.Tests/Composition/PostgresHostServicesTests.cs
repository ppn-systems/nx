// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Nx.Contracts.Tests;
using Nx.Host.Composition;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>
/// A service the PostgreSQL host forgets leaves its packets without an answer, and no test that runs without a database
/// notices. <c>PostgresHost.RunAsync</c> needs a live database before it builds the host and <c>Startup.BuildHost</c> does
/// not give its services back, so this reads the composition: every member of <see cref="HostServices"/> is assigned in
/// <c>Startup</c> from parameters of <c>BuildHost</c>, and <c>PostgresHost</c> passes each of those parameters.
/// </summary>
public sealed partial class PostgresHostServicesTests
{
    private const string StartupPath = "server/Nx.Host/Startup.cs";
    private const string PostgresHostPath = "server/Nx.Host/Composition/PostgresHost.cs";

    // A member the PostgreSQL host leaves null on purpose, with the reason.
    private static readonly Dictionary<string, string> s_nullOnPurpose = new(StringComparer.Ordinal);

    [Fact]
    public void EveryMemberOfHostServices_IsComposedByThePostgresHost()
    {
        string[] parameters = [.. typeof(Startup)
            .GetMethod(nameof(Startup.BuildHost), BindingFlags.Static | BindingFlags.NonPublic)!
            .GetParameters()
            .Select(p => p.Name!)];
        string startup = Code(StartupPath);
        Dictionary<string, string> assigned = Items(startup, "HostServices services = new()", '{')
            .Select(item => item.Split('=', 2))
            .ToDictionary(pair => pair[0].Trim(), pair => pair[1], StringComparer.Ordinal);
        HashSet<string> passed = PassedParameters(parameters);

        List<string> problems = [];
        foreach (PropertyInfo member in typeof(HostServices).GetProperties())
        {
            string[] sources = assigned.TryGetValue(member.Name, out string? expression)
                ? [.. Sources(startup, expression, parameters)]
                : [];
            string[] missing = [.. sources.Where(source => !passed.Contains(source))];
            bool composed = sources.Length > 0 && missing.Length == 0;
            if (s_nullOnPurpose.ContainsKey(member.Name))
            {
                if (composed)
                {
                    problems.Add($"HostServices.{member.Name} is composed; remove it from {nameof(s_nullOnPurpose)}.");
                }
            }
            else if (sources.Length == 0)
            {
                problems.Add($"HostServices.{member.Name} is null: assign it from a parameter of BuildHost in {StartupPath}.");
            }
            else if (missing.Length > 0)
            {
                problems.Add($"HostServices.{member.Name} is null: pass '{string.Join("', '", missing)}' to Startup.BuildHost in {PostgresHostPath}.");
            }
        }

        problems.AddRange(s_nullOnPurpose.Keys
            .Where(name => typeof(HostServices).GetProperty(name) is null)
            .Select(name => $"{nameof(s_nullOnPurpose)} names '{name}', which is no member of HostServices."));

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // A name that starts in lower case and is no member of something: a parameter or a local.
    [GeneratedRegex(@"(?<![\w.])[a-z]\w*")]
    private static partial Regex LocalNamePattern();

    [GeneratedRegex(@"^\s*(\w+)\s*:(?!:)(.*)$", RegexOptions.Singleline)]
    private static partial Regex NamedArgumentPattern();

    // Null itself, or a factory written to give it.
    [GeneratedRegex(@"(?:^|=>)\s*null!?\s*$")]
    private static partial Regex NullPattern();

    // The parameters an expression takes, directly or through the locals it names.
    private static IEnumerable<string> Sources(string startup, string expression, string[] parameters)
    {
        string text = expression;
        foreach (string name in Identifiers(expression).Except(parameters, StringComparer.Ordinal))
        {
            foreach (Match assignment in Regex.Matches(startup, $@"(?<![\w.]){name} = (?!new\(\))([^;]+);"))
            {
                text += " " + assignment.Groups[1].Value;
            }
        }

        return Identifiers(text).Intersect(parameters, StringComparer.Ordinal);
    }

    private static IEnumerable<string> Identifiers(string code)
        => LocalNamePattern().Matches(code).Select(m => m.Value).Distinct(StringComparer.Ordinal);

    private static HashSet<string> PassedParameters(string[] parameters)
    {
        HashSet<string> passed = new(StringComparer.Ordinal);
        List<string> arguments = Items(Code(PostgresHostPath), "Startup.BuildHost", '(');
        for (int i = 0; i < arguments.Count; i++)
        {
            Match named = NamedArgumentPattern().Match(arguments[i]);
            string name = named.Success ? named.Groups[1].Value : parameters[i];
            string value = named.Success ? named.Groups[2].Value : arguments[i];
            // A factory written to give null composes nothing either.
            if (!NullPattern().IsMatch(value))
            {
                _ = passed.Add(name);
            }
        }

        return passed;
    }

    // The text of a file without its comment lines.
    private static string Code(string path)
        => string.Join('\n', File.ReadAllLines(RepositoryFiles.PathOf(path)).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    // The comma-separated items of the first bracket that follows the anchor.
    private static List<string> Items(string code, string anchor, char open)
    {
        int at = code.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{anchor}' is not in the composition any more; adjust this test.");
        List<string> items = [];
        StringBuilder item = new();
        int depth = 0;
        bool quoted = false;
        for (int i = code.IndexOf(open, at + anchor.Length); i < code.Length; i++)
        {
            char c = code[i];
            if (c == '"' && code[i - 1] != '\\')
            {
                quoted = !quoted;
            }

            if (!quoted && c is '(' or '[' or '{' && ++depth == 1)
            {
                continue;
            }

            if (!quoted && c is ')' or ']' or '}' && --depth == 0)
            {
                break;
            }

            if (!quoted && c == ',' && depth == 1)
            {
                items.Add(item.ToString());
                _ = item.Clear();
            }
            else
            {
                _ = item.Append(c);
            }
        }

        items.Add(item.ToString());
        return [.. items.Where(text => !string.IsNullOrWhiteSpace(text))];
    }
}
