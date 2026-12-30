// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The files git would commit: the tracked ones and the new ones no ignore rule names.</summary>
internal static class CommittableFiles
{
    private static readonly Lazy<IReadOnlyList<string>> s_all = new(List);

    /// <summary>Paths from the repository root, with forward slashes.</summary>
    public static IReadOnlyList<string> All() => s_all.Value;

    private static IReadOnlyList<string> List()
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = RepositoryLayout.Root,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string argument in new[] { "ls-files", "-z", "--cached", "--others", "--exclude-standard" })
        {
            start.ArgumentList.Add(argument);
        }

        using Process git = Process.Start(start)!;
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);

        // A deleted file is still listed until it is staged, and a link to a folder is no file.
        List<string> files = [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(static file => File.Exists(Path.Combine(RepositoryLayout.Root, file)))];
        Assert.NotEmpty(files);
        return files;
    }
}
