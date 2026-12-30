// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The files git would commit: the tracked ones and the new ones no ignore rule names.</summary>
internal static class CommittableFiles
{
    private static readonly Lazy<IReadOnlyList<string>> s_all = new(List);

    /// <summary>Paths from the repository root, with forward slashes.</summary>
    public static IReadOnlyList<string> All() => s_all.Value;

    /// <summary>What git's attributes say for <c>eol</c> about each of the files.</summary>
    public static IReadOnlyList<(string Path, string Value)> EndOfLineAttributes()
    {
        // With -z each file is three fields: its path, the attribute's name and its value.
        string[] fields = Git(string.Join('\0', All()), "check-attr", "-z", "--stdin", "eol")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(All().Count * 3, fields.Length);
        return [.. fields.Chunk(3).Select(static file => (file[0], file[2]))];
    }

    private static string Git(string input, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = RepositoryLayout.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process git = Process.Start(start)!;
        // Read while writing: git answers as it reads, and a full pipe would stop both.
        Task<string> output = git.StandardOutput.ReadToEndAsync();
        git.StandardInput.Write(input);
        git.StandardInput.Close();
        string result = output.GetAwaiter().GetResult();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
        return result;
    }

    private static IReadOnlyList<string> List()
    {
        string output = Git(string.Empty, "ls-files", "-z", "--cached", "--others", "--exclude-standard");

        // A deleted file is still listed until it is staged, and a link to a folder is no file.
        List<string> files = [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(static file => File.Exists(Path.Combine(RepositoryLayout.Root, file)))];
        Assert.NotEmpty(files);
        return files;
    }
}
