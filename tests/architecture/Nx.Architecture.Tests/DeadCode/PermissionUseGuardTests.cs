// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>
/// A permission an administrator can tick changes something: the server names every node somewhere that is neither its
/// declaration nor the list of what the system roles are granted.
/// </summary>
public sealed partial class PermissionUseGuardTests
{
    // Declaring a node and granting it are not uses of it.
    private static readonly string[] s_notUses =
    [
        "server/Nx.Domain/Identity/Roles/Permissions.cs",
        "server/Nx.Domain/Identity/Roles/SystemRoleCatalog.cs",
    ];

    [Fact]
    public void EveryPermissionNode_IsNamedByTheServer()
    {
        (string Path, string Text)[] sources =
        [
            .. RepositoryLayout.SourceFiles("server")
                .Select(static file => (RepositoryLayout.Relative(file), File.ReadAllText(file))),
        ];
        Dictionary<string, string> nodes = Nodes();

        Assert.Equal(Permissions.AllNodes.Order(StringComparer.Ordinal), nodes.Values.Order(StringComparer.Ordinal));
        Assert.All(s_notUses, path => Assert.Contains(sources, s => s.Path == path));

        string[] unused = Unused(nodes, sources);
        Assert.True(
            unused.Length == 0,
            "Permission nodes that no code of server/ checks: ticking one changes nothing. Check the node where it decides " +
            "something, or delete it from Permissions, the catalog of the portal and both of its resource files.\n"
            + string.Join('\n', unused));
    }

    [Theory]
    [InlineData("server/Nx.Application/S.cs", "_ = p.HasPermission(Permissions.ChatMessagePin);", true)]
    [InlineData("server/Nx.Application/S.cs", "_ = p.HasPermission(\"chat.message.pin\");", true)]
    [InlineData("server/Nx.Application/S.cs", "_ = p.HasPermission(PermissionNames.ChatMessagePin);", true)]
    [InlineData("server/Nx.Application/S.cs", "Log(\"see https://x\", Permissions.ChatMessagePin);", true)]
    [InlineData("server/Nx.Application/S.cs", "Log(nameof(Permissions.ChatMessagePin));", false)]
    [InlineData("server/Nx.Application/S.cs", "Log(nameof(PermissionNames.ChatMessagePin));", false)]
    [InlineData("server/Nx.Application/S.cs", "/// <see cref=\"Permissions.ChatMessagePin\"/>", false)]
    [InlineData("server/Nx.Application/S.cs", "_ = p.HasPermission(Permissions.ChatMessagePinned);", false)]
    [InlineData("server/Nx.Domain/Identity/Roles/Permissions.cs", "Permissions.ChatMessagePin", false)]
    [InlineData("server/Nx.Domain/Identity/Roles/SystemRoleCatalog.cs", "Permissions.ChatMessagePin", false)]
    public void TheReader_CountsACheck_NotAMentionOrAGrant(string path, string text, bool used)
    {
        Dictionary<string, string> nodes = new() { [nameof(Permissions.ChatMessagePin)] = Permissions.ChatMessagePin };

        Assert.Equal(used ? [] : [Permissions.ChatMessagePin], Unused(nodes, [(path, text)]));
    }

    // Constant name to node, the wildcard left out.
    private static Dictionary<string, string> Nodes()
        => typeof(Permissions)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static field => field.IsLiteral && field.Name != nameof(Permissions.WildcardAll))
            .ToDictionary(static field => field.Name, static field => (string)field.GetRawConstantValue()!, StringComparer.Ordinal);

    private static string[] Unused(Dictionary<string, string> nodes, IReadOnlyList<(string Path, string Text)> sources)
    {
        string[] code =
        [
            .. sources.Where(static s => !s_notUses.Contains(s.Path, StringComparer.Ordinal))
                .Select(static s => NameOf().Replace(CSharpSource.WithoutComments(s.Text), " ")),
        ];

        return
        [
            .. nodes
                .Where(node =>
                {
                    Regex use = new(@"\bPermission(?:s|Names)\." + node.Key + @"\b|""" + Regex.Escape(node.Value) + '"', RegexOptions.CultureInvariant);
                    return !code.Any(use.IsMatch);
                })
                .Select(static node => node.Value)
                .Order(StringComparer.Ordinal),
        ];
    }

    // A node's name asked for as text checks nothing.
    [GeneratedRegex(@"\bnameof\s*\([^()]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex NameOf();
}
