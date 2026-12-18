// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Nx.Web.Tests;

/// <summary>
/// File access for the portal's static assets and sources. The test project has no Razor host and no reference to
/// <c>wasm/Nx.Web</c>, so the presentation layer is checked as text.
/// </summary>
internal static class PortalAssets
{
    private static readonly string s_root = FindRoot();

    public static string ReadWwwroot(string relative) => File.ReadAllText(WwwrootPath(relative));

    public static string ReadSource(string relative) => File.ReadAllText(Path.Combine(s_root, "wasm", "Nx.Web", relative));

    public static string WwwrootPath(string relative) => Path.Combine(s_root, "wasm", "Nx.Web", "wwwroot", relative);

    public static IEnumerable<string> RazorFiles()
        => Directory.EnumerateFiles(Path.Combine(s_root, "wasm", "Nx.Web"), "*.razor", SearchOption.AllDirectories);

    public static IEnumerable<string> WwwrootFiles(string pattern)
        => Directory.EnumerateFiles(Path.Combine(s_root, "wasm", "Nx.Web", "wwwroot"), pattern, SearchOption.AllDirectories);

    /// <summary>Returns the first line of <paramref name="text"/> matching <paramref name="pattern"/> as "file:line: text", or null.</summary>
    public static string? FirstMatch(string file, string text, string pattern)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i], pattern))
            {
                return $"{Path.GetRelativePath(s_root, file)}:{i + 1}: {lines[i].Trim()}";
            }
        }

        return null;
    }

    private static string FindRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Nx.sln not found above " + AppContext.BaseDirectory);
    }
}
