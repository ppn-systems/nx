// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Nx.UI.Tests has exactly one sanctioned way to get an Avalonia platform: the shared headless session declared in
/// <c>HeadlessCollection.cs</c>, used from classes in the "Headless" collection. Any other test class that touches an Avalonia
/// static runs in parallel with that session's start and teardown, so this guard rejects every other construct structurally.
/// The collection also runs alone: the session leaves Avalonia without a UI thread between resetting the dispatcher and
/// setting the application up for a dispatch, and a test of another collection that creates an Avalonia object then, also
/// indirectly through the code it tests, takes that place and makes the dispatch fail.
/// </summary>
public sealed partial class HeadlessPlatformOwnershipStructureTests
{
    private const string OwnerFile = "HeadlessCollection.cs";
    private const char LineFeed = (char)10;

    // Patterns are assembled from pieces so this file never matches its own scan.
    private static readonly string[] s_startPatterns =
    [
        "HeadlessUnitTest" + "Session.StartNew(",
        "UseHead" + "less(",
        "AppBuilder." + "Configure<",
        "class HeadlessTest" + "App",
        "class SharedHeadless" + "Session",
    ];

    private static readonly string[] s_singleDeclarations =
    [
        "class SharedHeadless" + "Session",
        "class HeadlessTest" + "App",
        "[CollectionDefinition(\"Head" + "less\", DisableParallelization = true)]",
    ];

    private static readonly string[] s_xunitIntegration =
    [
        "Avalonia" + "Fact",
        "Avalonia" + "Theory",
        "Avalonia" + "TestApplication",
        "Avalonia.Headless." + "XUnit",
    ];

    private static readonly string[] s_touchMarkers =
    [
        "using Ava" + "lonia",
        "Dispatcher." + "UIThread",
        "SharedHeadless" + "Session",
        "Headless" + "Windows",
    ];

    private static readonly string[] s_dispatcherFolders = ["app", "ui", Path.Combine("tests", "app")];

    private static string UiTestsFolder
        => Path.Combine(RepositoryLayout.Root, "tests", "app", "Nx.UI.Tests");

    [Fact]
    public void HeadlessPlatform_IsStartedOnlyInHeadlessCollectionFile()
    {
        List<string> hits = [];
        Dictionary<string, int> declarations = [];
        foreach (string pattern in s_singleDeclarations)
        {
            declarations[pattern] = 0;
        }

        foreach ((string relative, string text) in ReadUiTestFiles())
        {
            hits.AddRange(StartOutsideOwner(relative, text));
            foreach (string pattern in s_singleDeclarations)
            {
                declarations[pattern] += CountOccurrences(text, pattern);
            }
        }

        foreach ((string pattern, int count) in declarations)
        {
            if (count != 1)
            {
                hits.Add($"'{pattern}' is declared {count} times across Nx.UI.Tests; expected exactly once");
            }
        }

        Assert.True(
            hits.Count == 0,
            $"The headless platform may be started and declared only in {OwnerFile}:{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void NoAvaloniaXunitIntegration_IsUsed()
    {
        List<string> hits = [];
        foreach ((string relative, string text) in ReadUiTestFiles())
        {
            hits.AddRange(XunitIntegration(relative, text));
        }

        Assert.True(
            hits.Count == 0,
            $"Per-attribute Avalonia xUnit sessions start a second headless session on another thread:{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void EveryCollectionAttribute_UsesTheHeadlessCollection()
    {
        List<string> hits = [];
        foreach ((string relative, string text) in ReadUiTestFiles())
        {
            hits.AddRange(ForeignCollections(relative, text));
        }

        Assert.True(
            hits.Count == 0,
            $"Every [Collection(...)] in Nx.UI.Tests must name \"Headless\":{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void EveryTestFileThatTouchesAvalonia_IsInTheHeadlessCollection()
    {
        List<string> hits = [];
        foreach ((string relative, string text) in ReadUiTestFiles())
        {
            hits.AddRange(UnsynchronisedTestClasses(relative, text));
        }

        Assert.True(
            hits.Count == 0,
            $"Test classes that touch Avalonia must carry [Collection(\"Headless\")]:{Environment.NewLine}{string.Join(Environment.NewLine, hits)}");
    }

    [Fact]
    public void NoUiDispatcher_CallsThroughTheStaticDispatcher()
    {
        List<string> hits = [];
        int scanned = 0;
        foreach (string folder in s_dispatcherFolders)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, folder), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                scanned += UiDispatcherClass().Count(text);
                hits.AddRange(StaticCallsInDispatchers(RepositoryLayout.Relative(file), text));
            }
        }

        Assert.True(scanned > 5, $"Expected to find more than 5 IUIDispatcher implementations, found {scanned}.");
        Assert.True(
            hits.Count == 0,
            "An IUIDispatcher is posted to from pool threads. Take Dispatcher." + "UIThread into a field on the UI thread and use that:"
            + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void Scanner_FlagsSyntheticOffenders()
    {
        string dispatcher = "using Ava" + "lonia.Threading;\npublic sealed class A\n{\n    [Fact]\n    public void T() => Dispatcher." + "UIThread.Post(() => { });\n}\n";
        Assert.NotEmpty(UnsynchronisedTestClasses("tests/app/Nx.UI.Tests/A.cs", dispatcher));

        string xunit = "[Avalonia" + "Fact]\npublic void T() { }\n";
        Assert.NotEmpty(XunitIntegration("tests/app/Nx.UI.Tests/B.cs", xunit));

        string secondStart = "var s = HeadlessUnitTest" + "Session.StartNew(typeof(object));\n";
        Assert.NotEmpty(StartOutsideOwner("tests/app/Nx.UI.Tests/C.cs", secondStart));
        Assert.Empty(StartOutsideOwner("tests/app/Nx.UI.Tests/" + OwnerFile, secondStart));

        string pure = "using Ava" + "lonia.Controls;\npublic sealed class P\n{\n    [Fact]\n    public void T() { }\n}\n";
        Assert.Empty(UnsynchronisedTestClasses("tests/app/Nx.UI.Tests/P.cs", pure));

        string other = "[Collection(\"Other\")]\npublic sealed class D\n{\n    [Fact]\n    public void T() { }\n}\n";
        Assert.NotEmpty(ForeignCollections("tests/app/Nx.UI.Tests/D.cs", other));

        string sanctioned = "[Collection(\"Headless\")]\npublic sealed class E\n{\n    [Fact]\n    public void T() => _ = SharedHeadless" + "Session.Instance;\n}\n";
        Assert.Empty(UnsynchronisedTestClasses("tests/app/Nx.UI.Tests/E.cs", sanctioned));
        Assert.Empty(ForeignCollections("tests/app/Nx.UI.Tests/E.cs", sanctioned));

        string posting = "class F : IUIDispatcher\n{\n    public void Post(Action a)\n    {\n        Dispatcher." + "UIThread.Post(a);\n    }\n}\n";
        Assert.NotEmpty(StaticCallsInDispatchers("tests/app/Nx.UI.Tests/F.cs", posting));

        string held = "class G : IUIDispatcher\n{\n    private readonly Dispatcher _ui = Dispatcher." + "UIThread;\n}\nclass H\n{\n    void T() => Dispatcher." + "UIThread.RunJobs();\n}\n";
        Assert.Empty(StaticCallsInDispatchers("tests/app/Nx.UI.Tests/G.cs", held));
    }

    private static List<string> StaticCallsInDispatchers(string relative, string text)
    {
        List<string> hits = [];
        foreach (Match declaration in UiDispatcherClass().Matches(text))
        {
            // The body of the class, by its braces.
            int depth = 1;
            int end = declaration.Index + declaration.Length;
            while (end < text.Length && depth > 0)
            {
                depth += text[end] == '{' ? 1 : text[end] == '}' ? -1 : 0;
                end++;
            }

            foreach (Match call in StaticDispatcherCall().Matches(text[declaration.Index..end]))
            {
                hits.Add($"{relative}:{LineOf(text, declaration.Index + call.Index)}");
            }
        }

        return hits;
    }

    private static List<string> StartOutsideOwner(string relative, string text)
    {
        List<string> hits = [];
        if (relative.EndsWith("/" + OwnerFile, StringComparison.Ordinal))
        {
            return hits;
        }

        foreach (string pattern in s_startPatterns)
        {
            AddOccurrences(hits, relative, text, pattern);
        }

        return hits;
    }

    private static List<string> XunitIntegration(string relative, string text)
    {
        List<string> hits = [];
        foreach (string pattern in s_xunitIntegration)
        {
            AddOccurrences(hits, relative, text, pattern);
        }

        return hits;
    }

    private static List<string> ForeignCollections(string relative, string text)
    {
        List<string> hits = [];
        foreach (Match match in AnyCollectionAttribute().Matches(text))
        {
            if (!HeadlessCollectionAttribute().IsMatch(match.Value))
            {
                hits.Add($"{relative}:{LineOf(text, match.Index)}");
            }
        }

        return hits;
    }

    private static List<string> UnsynchronisedTestClasses(string relative, string text)
    {
        List<string> hits = [];
        if (relative.EndsWith("/" + OwnerFile, StringComparison.Ordinal) || !TouchesAvalonia(text))
        {
            return hits;
        }

        MatchCollection classes = TopLevelClass().Matches(text);
        for (int i = 0; i < classes.Count; i++)
        {
            Match declaration = classes[i];
            int bodyEnd = i + 1 < classes.Count ? classes[i + 1].Index : text.Length;
            string body = text[declaration.Index..bodyEnd];
            if (!TestAttribute().IsMatch(body) || !UsesAvaloniaTypes().IsMatch(body))
            {
                continue;
            }

            string before = text[..declaration.Index];
            int blank = before.LastIndexOf("\n\n", StringComparison.Ordinal);
            string attributeBlock = blank < 0 ? before : before[(blank + 2)..];
            if (!HeadlessCollectionAttribute().IsMatch(attributeBlock))
            {
                hits.Add($"{relative}:{LineOf(text, declaration.Index)} (class {declaration.Groups["name"].Value})");
            }
        }

        return hits;
    }

    private static bool TouchesAvalonia(string text)
    {
        foreach (string marker in s_touchMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddOccurrences(List<string> hits, string relative, string text, string pattern)
    {
        int index = text.IndexOf(pattern, StringComparison.Ordinal);
        while (index >= 0)
        {
            hits.Add($"{relative}:{LineOf(text, index)} ('{pattern}')");
            index = text.IndexOf(pattern, index + pattern.Length, StringComparison.Ordinal);
        }
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0;
        int index = text.IndexOf(pattern, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(pattern, index + pattern.Length, StringComparison.Ordinal);
        }

        return count;
    }

    private static int LineOf(string text, int index)
    {
        int number = 1;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == LineFeed)
            {
                number++;
            }
        }

        return number;
    }

    private static List<(string Relative, string Text)> ReadUiTestFiles()
    {
        List<(string Relative, string Text)> files = [];
        foreach (string file in Directory.EnumerateFiles(UiTestsFolder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            files.Add((relative, File.ReadAllText(file)));
        }

        Assert.True(files.Count > 40, $"Expected to scan more than 40 Nx.UI.Tests files, scanned {files.Count}.");
        return files;
    }

    [GeneratedRegex(@"\[Collection\([^)]*\)\]", RegexOptions.CultureInvariant)]
    private static partial Regex AnyCollectionAttribute();

    [GeneratedRegex("""\[Collection\("Headless"\)\]""", RegexOptions.CultureInvariant)]
    private static partial Regex HeadlessCollectionAttribute();

    [GeneratedRegex(@"^(?:public |internal )?(?:sealed |static |abstract |partial )*class (?<name>\w+)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex TopLevelClass();

    // A test class needs the collection when its own body names an Avalonia type or the shared session; pure view-model
    // classes that merely share a file with a headless class are not racing the platform.
    [GeneratedRegex(@"\b(?:Window|Dispatcher|Application|Control|TopLevel|SharedHeadlessSession|HeadlessWindows|AvaloniaHeadlessPlatform)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UsesAvaloniaTypes();

    [GeneratedRegex(@"\bclass\s+\w+(?:\([^)]*\))?\s*:[^{;]*\bIUIDispatcher\b[^{;]*\{", RegexOptions.CultureInvariant)]
    private static partial Regex UiDispatcherClass();

    // A call or a member read on the static property; keeping it in a field or a local is the remedy.
    [GeneratedRegex(@"\bDispatcher\.UIThread\s*\.", RegexOptions.CultureInvariant)]
    private static partial Regex StaticDispatcherCall();

    [GeneratedRegex(@"\[(?:Fact|Theory)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TestAttribute();
}
