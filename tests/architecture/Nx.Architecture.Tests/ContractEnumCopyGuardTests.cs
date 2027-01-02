// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The server and the satellites use the contract enums themselves (D1): none of them declares an enum whose members and
/// numbers equal those of a contract enum. The declarations are read from source, so that a project no test can load (the
/// Sidecar) is covered too.
/// </summary>
public sealed partial class ContractEnumCopyGuardTests
{
    // "<file>: <enum>" of a copy that has to stay, with the reason.
    private static readonly IReadOnlyDictionary<string, string> s_allowed = new Dictionary<string, string>(StringComparer.Ordinal);

    [Fact]
    public void ServerAndSatellites_DeclareNoCopyOfAContractEnum()
    {
        Dictionary<string, string> contracts = ContractEnums();
        string[] files = RepositoryLayout.SourceFiles("server", "satellites");
        (string Key, string Members)[] declared = [.. files.SelectMany(static file => Declarations(RepositoryLayout.ReadText(RepositoryLayout.Relative(file)))
            .Select(e => (RepositoryLayout.Relative(file) + ": " + e.Name, e.Members)))];

        Assert.True(contracts.Count > 20, "The contract enums were not loaded.");
        Assert.Contains(declared, static e => e.Key.EndsWith(": PushDeliveryState", StringComparison.Ordinal));
        string[] copies = [.. declared
            .Where(e => contracts.ContainsKey(e.Members) && !s_allowed.ContainsKey(e.Key))
            .Select(e => $"{e.Key} copies {contracts[e.Members]}")];
        Assert.True(copies.Length == 0, "Use the contract enum (D1): " + string.Join(", ", copies));
        Assert.Empty(s_allowed.Keys.Except(declared.Select(static e => e.Key), StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("public enum Copy : short { Fcm = 1, Apns = 2, Wns = 3, }")]
    [InlineData("internal enum Copy\n{\n    /// <summary>A, b.</summary>\n    Wns = 3,\n    Fcm = 1,\n    // Apns = 9,\n    Apns = 2\n}")]
    [InlineData("enum Copy { Fcm = 1, Apns, Wns }")]
    public void Scan_FindsACopy(string source)
    {
        (string name, string members) = Assert.Single(Declarations(source));

        Assert.Equal("Copy", name);
        Assert.Equal("Nx.Contracts.Identity.Push.PushProvider", ContractEnums()[members]);
    }

    [Theory]
    [InlineData("enum Other { Fcm = 1, Apns = 2 }")]
    [InlineData("enum Other { Fcm = 1, Apns = 2, Wns = 4 }")]
    [InlineData("enum Other { Fcm, Apns, Wns }")]
    public void Scan_TellsADifferentEnumApart(string source)
        => Assert.False(ContractEnums().ContainsKey(Assert.Single(Declarations(source)).Members));

    // Members and numbers of each contract enum, to its full name.
    private static Dictionary<string, string> ContractEnums()
    {
        Dictionary<string, string> enums = new(StringComparer.Ordinal);
        foreach (Type type in RepositoryLayout.Assemblies
            .Where(static a => a.Project.Layer == "contracts")
            .SelectMany(static a => a.Assembly.GetExportedTypes())
            .Where(static t => t.IsEnum))
        {
            _ = enums.TryAdd(
                Signature(Enum.GetNames(type).Select(name => (name, Convert.ToInt64(Enum.Parse(type, name), CultureInfo.InvariantCulture)))),
                type.FullName!);
        }

        return enums;
    }

    private static string Signature(IEnumerable<(string Name, long Value)> members)
        => string.Join(";", members.Select(static m => m.Name + "=" + m.Value.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal));

    private static IEnumerable<(string Name, string Members)> Declarations(string source)
    {
        foreach (Match declaration in EnumDeclaration().Matches(Comment().Replace(source, string.Empty)))
        {
            List<(string Name, long Value)> members = [];
            long next = 0;
            foreach (string part in Attribute().Replace(declaration.Groups["body"].Value, string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                string[] sides = part.Split('=', StringSplitOptions.TrimEntries);
                // A value that is not a plain number throws here and names itself.
                long value = sides.Length > 1 ? long.Parse(sides[1], CultureInfo.InvariantCulture) : next;
                members.Add((sides[0], value));
                next = value + 1;
            }

            yield return (declaration.Groups["name"].Value, Signature(members));
        }
    }

    [GeneratedRegex(@"\benum\s+(?<name>[A-Za-z_]\w*)\s*(?::\s*\w+\s*)?\{(?<body>[^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex EnumDeclaration();

    [GeneratedRegex(@"//[^\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex Comment();

    [GeneratedRegex(@"^\s*\[[^\]]*\]", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();
}
