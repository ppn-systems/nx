// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the shape of the capture-protection code: AOT-safe native interop, no WDA_MONITOR, platform code only under app/.</summary>
public sealed partial class ContentProtectionStructureTests
{
    private static readonly string[] s_workspacePartials =
    [
        "Avatars", "Composer", "Connection", "Contacts", "Details", "Modals", "Omnichannel", "RoomModals", "Sidebar", "Timeline",
    ];

    private static string Path_(params string[] parts) => Path.Combine([RepositoryLayout.Root, .. parts]);

    private static IEnumerable<string> ProtectionFiles()
    {
        foreach (string f in Directory.EnumerateFiles(Path_("app", "Nx.Shell", "Platform", "ContentProtection"), "*.cs"))
        {
            yield return f;
        }

        yield return Path_("app", "Nx.Android", "Security", "AndroidContentProtectionService.cs");
        yield return Path_("app", "Nx.iOS", "Security", "IosContentProtectionService.cs");
    }

    [Fact]
    public void ProtectionFiles_UseNoReflectionOrDllImport()
    {
        string[] forbidden = ["[DllImport", "GetDelegateForFunctionPointer", "Activator.", "Type.GetType(", "Assembly.Load"];
        foreach (string file in ProtectionFiles())
        {
            string source = File.ReadAllText(file);
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void NativeImports_AreLibraryImportOnPartialMethods()
    {
        foreach (string name in new[] { "WindowsDisplayAffinityNative.cs", "ObjCRuntimeNative.cs" })
        {
            string source = File.ReadAllText(Path_("app", "Nx.Shell", "Platform", "ContentProtection", name));
            Assert.True(LibraryImportAttribute().Count(source) >= 1, name);
            Assert.DoesNotContain("static extern", source, StringComparison.Ordinal);
            Assert.Equal(LibraryImportAttribute().Count(source), StaticPartial().Count(source));
        }

        foreach (string file in ProtectionFiles())
        {
            Assert.DoesNotContain("static extern", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SetWindowDisplayAffinity_IsReferencedOnlyByTheNativeAndWindowsFiles()
    {
        string[] allowed = ["WindowsDisplayAffinityNative.cs", "WindowsCaptureExclusion.cs"];
        foreach (string file in Directory.EnumerateFiles(Path_("app"), "*.cs", SearchOption.AllDirectories)
                     .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                         && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            if (File.ReadAllText(file).Contains("SetWindowDisplayAffinity", StringComparison.Ordinal))
            {
                Assert.Contains(Path.GetFileName(file), allowed);
            }
        }
    }

    [Fact]
    public void WindowsCaptureExclusion_UsesExcludeFromCaptureAndNeverWdaMonitor()
    {
        string source = File.ReadAllText(Path_("app", "Nx.Shell", "Platform", "ContentProtection", "WindowsCaptureExclusion.cs"));

        Assert.Contains("0x11", source, StringComparison.Ordinal);
        Assert.DoesNotContain("WDA_MONITOR", source, StringComparison.Ordinal);
        Assert.DoesNotContain("0x1;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CoreAndViewModels_ReferenceNoPlatformCode()
    {
        foreach (string project in new[] { "Nx.UI.Core", "Nx.UI.ViewModels" })
        {
            foreach (string file in Directory.EnumerateFiles(Path_("ui", project), "*.cs", SearchOption.AllDirectories)
                         .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                             && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            {
                string source = File.ReadAllText(file);
                Assert.False(PlatformUsing().IsMatch(source), file);
            }
        }
    }

    [Fact]
    public void WorkspaceViewModel_HasNoNewPartialFiles()
    {
        string dir = Path_("ui", "Nx.UI.ViewModels", "Workspace");
        string[] actual = [.. Directory.EnumerateFiles(dir, "WorkspaceViewModel.*.cs").Select(static f => Path.GetFileName(f).Split('.')[1]).Order(StringComparer.Ordinal)];

        Assert.Equal([.. s_workspacePartials.Order(StringComparer.Ordinal)], actual);
    }

    [GeneratedRegex(@"\[LibraryImport\(")]
    private static partial Regex LibraryImportAttribute();

    [GeneratedRegex(@"static partial (?!class)")]
    private static partial Regex StaticPartial();

    [GeneratedRegex(@"^\s*using\s+(Nx\.Shell|Android\.|UIKit|Foundation)\b", RegexOptions.Multiline)]
    private static partial Regex PlatformUsing();
}
