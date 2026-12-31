// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Nx.Contracts.Tests;

/// <summary>
/// The files of the checkout, for the tests that read them. A test project may read what it references, links or declares
/// with <c>&lt;ReadsAtRunTime&gt;</c>, and nothing else: CI runs its tests for a change of those only
/// (<c>scripts/ci-select.py</c>, which also answers here). The projects that need it link this file.
/// </summary>
internal static class RepositoryFiles
{
    private static readonly Lazy<string> s_root = new(FindRoot);
    private static readonly Lazy<string[]> s_allowed = new(Allowed);

    /// <summary>The full path of a file or folder, named from the root of the repository with slashes.</summary>
    public static string PathOf(string relative)
    {
        string full = Path.GetFullPath(Path.Combine(s_root.Value, relative));
        string from = Relative(full);
        return s_allowed.Value.Any(one => one.EndsWith('/') ? $"{from}/".StartsWith(one, StringComparison.Ordinal) : from == one)
            ? full
            : throw new InvalidOperationException(
                $"{from} is read, although {Assembly.GetExecutingAssembly().GetName().Name} does not reference it. "
                + "Declare it in the project file with <ReadsAtRunTime Include=\"...\" />, or CI does not run these tests when it changes.");
    }

    /// <summary>A full path as named from the root of the repository, with slashes.</summary>
    public static string Relative(string full) => Path.GetRelativePath(s_root.Value, full).Replace('\\', '/');

    // Found above the test output: the path of a source file is not one on disk in a CI build, which writes /_/ for the checkout.
    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Nx.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root (Nx.sln) not found above the test output.");
    }

    private static string[] Allowed()
    {
        string name = Assembly.GetExecutingAssembly().GetName().Name + ".csproj";
        string project = Relative(Only(Directory.GetFiles(Path.Combine(s_root.Value, "tests"), name, SearchOption.AllDirectories), name));
        ProcessStartInfo start = new(OperatingSystem.IsWindows() ? "python" : "python3")
        {
            WorkingDirectory = s_root.Value,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[] { "-I", "scripts/ci-select.py", "--reads", project })
        {
            start.ArgumentList.Add(argument);
        }

        using Process python = Process.Start(start)!;
        System.Threading.Tasks.Task<string> error = python.StandardError.ReadToEndAsync();
        string output = python.StandardOutput.ReadToEnd();
        python.WaitForExit();
        return python.ExitCode == 0
            ? output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            : throw new InvalidOperationException(error.GetAwaiter().GetResult());
    }

    private static string Only(IReadOnlyList<string> found, string name)
        => found.Count == 1 ? found[0] : throw new InvalidOperationException($"{found.Count} projects are called {name}.");
}
