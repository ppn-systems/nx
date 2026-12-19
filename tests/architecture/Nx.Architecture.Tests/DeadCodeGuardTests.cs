// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the dead-code analyzers as build errors, forbids suppressing them, and fails on production declarations that nothing references.</summary>
public sealed partial class DeadCodeGuardTests
{
    // CA1812 is deliberately not pinned yet: it fails 5 DI-instantiated classes in wasm/Nx.Web (see blocker issue). Add it here once that is resolved.
    private static readonly string[] s_ruleIds = ["IDE0005", "IDE0051", "IDE0052", "IDE0060", "CA1823"];

    private static readonly string[] s_neverSuppressedIds = [.. s_ruleIds, "CA1812"];

    private static readonly string[] s_skippedDirectories = [".git", "bin", "obj", "node_modules", "artifacts", "TestResults"];

    private static readonly string[] s_guardFiles =
    [
        "tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs",
        "tests/architecture/Nx.Architecture.Tests/DeadDeclarationScanner.cs",
    ];

    // Every entry needs a concrete reason.
    private static readonly Dictionary<string, string> s_suppressionAllowList = new(StringComparer.Ordinal)
    {
        ["app/Nx.Shell/Platform/Protection/LibsecretNative.cs"] = "InlineArray element is read by the runtime layout, not by code.",
        ["tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs"] = "This test file names the rule IDs.",
    };

    // Key = relative/path.cs:Name, value = mandatory reason.
    private static readonly Dictionary<string, string> s_unreferencedAllowList = new(StringComparer.Ordinal)
    {
        ["ui/Nx.UI.Components/Converters/ByteArrayToBitmapConverter.cs:ConvertBack"] = "Avalonia IValueConverter.ConvertBack is invoked by the binding engine, never by name.",
        ["app/Nx.Android/Application.cs:AndroidApplication"] = "Android application class instantiated by the OS through the [Application] manifest entry.",
        ["app/Nx.Android/MainActivity.cs:MainActivity"] = "Android activity instantiated by the OS through the [Activity] manifest entry.",
    };

    [Fact]
    public void DeadCodeAnalyzers_ArePinnedAsErrorInEditorConfig()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepositoryLayout.Root, ".editorconfig"));
        foreach (string id in s_ruleIds)
        {
            Assert.True(HasSetting(lines, $"dotnet_diagnostic.{id}.severity", "error"), $"{id} must be pinned as error.");
        }

        Assert.True(HasSetting(lines, "dotnet_code_quality_unused_parameters", "all"));
    }

    [Fact]
    public void BuildConfiguration_TreatsWarningsAsErrorsAndEnforcesCodeStyle()
    {
        XDocument props = XDocument.Load(Path.Combine(RepositoryLayout.Root, "Directory.Build.props"));
        foreach (string property in new[] { "TreatWarningsAsErrors", "EnforceCodeStyleInBuild", "GenerateDocumentationFile" })
        {
            Assert.Contains(props.Descendants(property), el => string.Equals(el.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
        }

        string[] lines = File.ReadAllLines(Path.Combine(RepositoryLayout.Root, ".editorconfig"));
        Assert.True(HasSetting(lines, "dotnet_analyzer_diagnostic.severity", "warning"));
    }

    [Fact]
    public void DeadCodeRules_AreNeverSuppressed()
    {
        string ids = string.Join('|', s_neverSuppressedIds);
        Regex suppression = new($@"#pragma\s+warning\s+disable.*\b({ids})\b|SuppressMessage.*\b({ids})\b|<NoWarn>.*\b({ids})\b|WarningsNotAsErrors.*\b({ids})\b|NoWarn.*\b({ids})\b", RegexOptions.CultureInvariant);
        Regex severity = new($@"dotnet_diagnostic\.({ids})\.severity\s*=\s*(?<value>\w+)", RegexOptions.CultureInvariant);

        List<string> hits = [];
        foreach (string file in EnumerateFiles(RepositoryLayout.Root))
        {
            string relative = RepositoryLayout.Relative(file);
            if (!IsScanned(file) || s_suppressionAllowList.ContainsKey(relative))
            {
                continue;
            }

            int lineNumber = 0;
            foreach (string line in File.ReadLines(file))
            {
                lineNumber++;
                Match sev = severity.Match(line);
                bool badSeverity = sev.Success && !string.Equals(sev.Groups["value"].Value, "error", StringComparison.Ordinal);
                if (badSeverity || suppression.IsMatch(line))
                {
                    hits.Add($"{relative}:{lineNumber}: {line.Trim()}");
                }
            }
        }

        Assert.True(hits.Count == 0, $"Dead-code rules must never be suppressed ({hits.Count}):\n" + string.Join('\n', hits.Take(50)));
    }

    [Fact]
    public void NoProductionDeclaration_IsUnreferencedAnywhere()
    {
        List<(string Path, string Text)> sources = [];
        HashSet<string> production = new(StringComparer.Ordinal);
        foreach (string file in EnumerateFiles(RepositoryLayout.Root))
        {
            string relative = RepositoryLayout.Relative(file);
            if (!IsReferenceSource(relative) || s_guardFiles.Contains(relative, StringComparer.Ordinal))
            {
                continue;
            }

            sources.Add((relative, File.ReadAllText(file)));
            if (RepositoryLayout.Layers.Contains(relative[..Math.Max(0, relative.IndexOf('/', StringComparison.Ordinal))], StringComparer.Ordinal))
            {
                _ = production.Add(relative);
            }
        }

        IReadOnlyList<string> unreferenced = DeadDeclarationScanner.FindUnreferenced(sources, production, s_unreferencedAllowList);
        Assert.True(unreferenced.Count == 0, $"Unreferenced production declarations ({unreferenced.Count}); delete them:\n" + string.Join('\n', unreferenced));
    }

    [Fact]
    public void Scanner_FlagsUnreferencedMethod_AndHonoursCommandAndAllowList()
    {
        HashSet<string> production = new(StringComparer.Ordinal) { "a/A.cs", "a/B.cs" };
        Dictionary<string, string> none = [];

        const string unused = "public sealed class A\n{\n    public static bool Unused() => true;\n}\n";
        Assert.Equal(["a/A.cs: Unused"], DeadDeclarationScanner.FindUnreferenced([("a/A.cs", unused)], production, none).Where(static r => r.EndsWith("Unused", StringComparison.Ordinal)));

        IReadOnlyList<string> referenced = DeadDeclarationScanner.FindUnreferenced([("a/A.cs", unused), ("a/B.cs", "class B { void M() { A.Unused(); } }")], production, none);
        Assert.DoesNotContain(referenced, static r => r.EndsWith("Unused", StringComparison.Ordinal));

        const string relay = "public sealed class R\n{\n    [RelayCommand]\n    public Task DoAsync() => Task.CompletedTask;\n}\n";
        IReadOnlyList<string> viaCommand = DeadDeclarationScanner.FindUnreferenced([("a/A.cs", relay), ("a/B.cs", "x.DoCommand.Execute(null);")], production, none);
        Assert.DoesNotContain(viaCommand, static r => r.EndsWith("DoAsync", StringComparison.Ordinal));

        Dictionary<string, string> allow = new(StringComparer.Ordinal) { ["a/A.cs:Unused"] = "reason" };
        IReadOnlyList<string> allowed = DeadDeclarationScanner.FindUnreferenced([("a/A.cs", unused)], production, allow);
        Assert.DoesNotContain(allowed, static r => r.EndsWith("Unused", StringComparison.Ordinal));

        // An unused type that mentions its own name (constructor, factory, cref) is still dead; a type used by another type is not.
        const string orphan = "/// <summary>See <see cref=\"Orphan\"/>.</summary>\npublic sealed class Orphan\n{\n    public Orphan() { }\n\n    public static Orphan Create() => new Orphan();\n\n    public Type Self => typeof(Orphan);\n}\n";
        Assert.Equal(["a/A.cs: Orphan"], DeadDeclarationScanner.FindUnreferenced([("a/A.cs", orphan)], production, none).Where(static r => r.EndsWith("Orphan", StringComparison.Ordinal)).Distinct());
        IReadOnlyList<string> usedType = DeadDeclarationScanner.FindUnreferenced([("a/A.cs", orphan), ("a/B.cs", "class Other { Orphan o = Orphan.Create(); }")], production, none);
        Assert.DoesNotContain(usedType, static r => r.EndsWith("Orphan", StringComparison.Ordinal));
        IReadOnlyList<string> sameFileUse = DeadDeclarationScanner.FindUnreferenced([("a/A.cs", orphan + "internal sealed class Other { Orphan o = new Orphan(); }")], production, none);
        Assert.DoesNotContain(sameFileUse, static r => r.EndsWith("Orphan", StringComparison.Ordinal));

        Dictionary<string, string> empty = new(StringComparer.Ordinal) { ["a/A.cs:Unused"] = " " };
        _ = Assert.Throws<ArgumentException>(() => DeadDeclarationScanner.FindUnreferenced([("a/A.cs", unused)], production, empty));
    }

    [Fact]
    public void ChatDomainPolicy_DoesNotExposeUnusedRecallHelper()
    {
        Type policy = typeof(Nx.Domain.Chat.ChatDomainPolicy);
        Assert.Null(policy.GetMethod("IsWithinAuthorRecallWindow", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance));

        FieldInfo? window = policy.GetField("AuthorRecallWindow", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(window);
        Assert.Equal(TimeSpan.FromHours(24), window.GetValue(null));
    }

    private static bool HasSetting(string[] lines, string key, string value)
    {
        foreach (string line in lines)
        {
            string content = line.Split('#')[0];
            int eq = content.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && content[..eq].Trim() == key && content[(eq + 1)..].Trim() == value)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsScanned(string file)
    {
        string name = Path.GetFileName(file);
        string ext = Path.GetExtension(file);
        return ext is ".cs" or ".csproj" or ".props" or ".targets" or ".globalconfig"
            || name is ".editorconfig" or "GlobalSuppressions.cs";
    }

    private static bool IsReferenceSource(string relative)
    {
        string ext = Path.GetExtension(relative);
        return ext is ".cs" or ".axaml" or ".razor" or ".xaml" or ".csproj" or ".json" or ".props" or ".targets" or ".js" or ".html" or ".cshtml";
    }

    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            yield return file;
        }

        foreach (string sub in Directory.EnumerateDirectories(directory))
        {
            if (s_skippedDirectories.Contains(Path.GetFileName(sub), StringComparer.Ordinal))
            {
                continue;
            }

            foreach (string file in EnumerateFiles(sub))
            {
                yield return file;
            }
        }
    }
}
