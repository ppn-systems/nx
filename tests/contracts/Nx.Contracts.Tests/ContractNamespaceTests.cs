// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>In Common, Identity, Chat and Omnichannel the namespace is the folder, and a packet's direction is its last segment.</summary>
public sealed class ContractNamespaceTests
{
    private static readonly string[] s_modules = ["Common", "Identity", "Chat", "Omnichannel"];

    [Fact]
    public void OmnichannelModuleRoot_HoldsOnlyTheOpCodeRegistryAndChannelKind()
    {
        IEnumerable<string> atRoot = typeof(OmnichannelOpCode).Assembly.GetExportedTypes()
            .Where(static t => t.Namespace == "Nx.Contracts.Omnichannel")
            .Select(static t => t.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal([nameof(ChannelKind), nameof(OmnichannelOpCode)], atRoot);
    }

    [Fact]
    public void ContractTypes_NamespaceMatchesFolder_WithDirectionLast()
    {
        string contractsRoot = Path.GetFullPath(Path.Combine(ContractReflection.FindContractsTestDir(), "..", "..", "..", "contracts"));
        List<string> problems = [];

        foreach (string module in s_modules)
        {
            string root = $"Nx.Contracts.{module}";
            string moduleDir = Path.Combine(contractsRoot, root);
            foreach (string file in Directory.EnumerateFiles(moduleDir, "*.cs", SearchOption.AllDirectories))
            {
                string[] segments = Path.GetRelativePath(moduleDir, file).Split(Path.DirectorySeparatorChar);
                if (segments[0] is "bin" or "obj")
                {
                    continue;
                }

                string expected = string.Join('.', [root, .. segments[..^1]]);
                if (!File.ReadLines(file).Contains($"namespace {expected};", StringComparer.Ordinal))
                {
                    problems.Add($"{file} is not in namespace {expected}.");
                }
            }

            Type[] packets = [.. ContractReflection.GetPackets().Where(t => t.FullName!.StartsWith(root + ".", StringComparison.Ordinal))];
            Assert.NotEmpty(packets);

            foreach (Type packet in packets)
            {
                string ns = packet.Namespace!;
                bool directed = ns.EndsWith(".C2S", StringComparison.Ordinal) || ns.EndsWith(".S2C", StringComparison.Ordinal);

                // MutationResult is the frozen shared acknowledgement and sits at the Common module root.
                if (packet.Name != "MutationResult" && (!directed || ns == $"{root}.C2S" || ns == $"{root}.S2C"))
                {
                    problems.Add($"{packet.FullName} is not in {root}.<Feature>.C2S or .S2C.");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
