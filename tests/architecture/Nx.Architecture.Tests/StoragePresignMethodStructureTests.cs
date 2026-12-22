// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guard for the presign method vocabulary.</summary>
public sealed class StoragePresignMethodStructureTests
{
    private static IEnumerable<string> Sources(string relativeDirectory)
    {
        string root = Path.Combine(RepositoryLayout.Root, relativeDirectory);
        string sep = Path.DirectorySeparatorChar.ToString();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(sep + "obj" + sep, StringComparison.Ordinal) && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal));
    }

    [Fact]
    public void PresignMethodLiterals_LiveOnlyInTheDomainPolicy()
    {
        string[] literals = ["\"PUT\"", "\"GET\"", "\"HEAD\"", "\"DELETE\""];
        string[] roots = ["server/Nx.Application/Storage", "server/Nx.Infrastructure/Storage", "satellites/Nx.Sidecar"];
        List<string> offenders = [];
        foreach (string file in roots.SelectMany(Sources))
        {
            string text = File.ReadAllText(file);
            foreach (string literal in literals)
            {
                if (text.Contains(literal, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetRelativePath(RepositoryLayout.Root, file)} contains {literal}");
                }
            }
        }

        Assert.Empty(offenders);
    }
}
