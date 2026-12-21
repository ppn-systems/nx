// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps wasm/Nx.Web construction visible to CA1812 (no hidden generic DI activation, no InternalsVisibleTo).</summary>
public sealed class WebCompositionStructureTests
{
    private static readonly string[] s_services = ["ToastService", "BrowserCrossTabLock", "UpdateBridge", "SocketSessionFactory"];

    [Fact]
    public void Portal_SwitchesCultureAtStartup_LoadsAllGlobalizationData()
    {
        string program = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Program.cs"));
        bool switchesCulture = program.Contains("CultureInfo.DefaultThreadCurrentCulture =", StringComparison.Ordinal)
            || program.Contains("CultureInfo.DefaultThreadCurrentUICulture =", StringComparison.Ordinal);
        Assert.True(switchesCulture, "Program.cs no longer switches the culture at startup; revisit this guard.");

        string project = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Nx.Web.csproj"));
        Assert.Contains("<BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>", project, StringComparison.Ordinal);
        Assert.Contains("<InvariantGlobalization>false</InvariantGlobalization>", project, StringComparison.Ordinal);
    }

    [Fact]
    public void Program_ConstructsPortalServicesExplicitly()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Program.cs"));
        foreach (string name in s_services)
        {
            Assert.Contains($"new {name}(", text, StringComparison.Ordinal);
            Regex hidden = new($@"Add(Singleton|Scoped|Transient)<[^()]*\b{name}\b[^()]*>\(\)", RegexOptions.CultureInvariant);
            Assert.False(hidden.IsMatch(text), $"{name} must be built by a factory, not a parameterless generic registration (it would hide construction from CA1812).");
        }
    }

    [Fact]
    public void StringsMarker_IsPublicAndSealedWithResourcesBeside()
    {
        Type marker = typeof(Nx.Web.Strings);
        Assert.True(marker.IsPublic);
        Assert.True(marker.IsSealed);
        Assert.Equal("Nx.Web", marker.Namespace);
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Resources/Strings.resx")));
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Resources/Strings.en.resx")));
    }

    [Fact]
    public void WebProject_DoesNotOpenInternalsToOtherAssemblies()
    {
        const string message = "InternalsVisibleTo in Nx.Web would mask CA1812 for the whole project.";
        string dir = Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web");
        XDocument project = XDocument.Load(Path.Combine(dir, "Nx.Web.csproj"));
        Assert.False(project.Descendants("InternalsVisibleTo").Any(), message);

        string[] hits = [.. Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(static p => p is "bin" or "obj"))
            .Where(static f => File.ReadAllText(f).Contains("InternalsVisibleTo", StringComparison.Ordinal))];
        Assert.True(hits.Length == 0, message + "\n" + string.Join('\n', hits));
    }
}
