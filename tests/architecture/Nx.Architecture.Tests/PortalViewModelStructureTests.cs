// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Admin portal security invariants that no behaviour test reaches: no token logging or storage in the session layer,
/// no TOFU probe or key save outside the trust flow, and a session vault scoped per server.
/// </summary>
public sealed partial class PortalViewModelStructureTests
{
    private static readonly string[] s_sessionCollaborators =
    [
        "Session/SessionTransport.cs",
        "Session/SessionConnector.cs",
        "Session/SessionVaultKeeper.cs",
        "Session/SessionRestorer.cs",
        "Session/ReconnectLoop.cs",
        "Session/PendingSignIn.cs",
    ];

    private static readonly string[] s_browserOrLoggingTokens =
    [
        "localStorage",
        "sessionStorage",
        "IJSRuntime",
        "ILogger",
        "Console.",
        "HttpClient",
        "indexedDB",
        "document.cookie",
    ];

    private static string ViewModels => Path.Combine(RepositoryLayout.Root, "wasm", "Nx.Web.ViewModels");

    [Fact]
    public void SessionLayer_NeverLogsOrWritesBrowserStorage()
    {
        foreach (string path in SessionLayerFiles())
        {
            string text = File.ReadAllText(path);
            foreach (string token in s_browserOrLoggingTokens)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{Path.GetFileName(path)} must not contain '{token}'.");
            }
        }
    }

    [Fact]
    public void BrowserTofu_IsNeverEnabledOrSavedOutsideTheTrustFlow()
    {
        string wasm = Path.Combine(RepositoryLayout.Root, "wasm");
        string probeFile = Path.Combine(wasm, "Nx.Web", "Services", "BrowserServerKeyProbe.cs");
        foreach (string path in SourceFiles(wasm))
        {
            string text = File.ReadAllText(path);
            string name = Path.GetFileName(path);

            // (a) + (b): the probe client owns the TOFU flags; nothing in wasm/ sets them.
            Assert.False(TofuProbeOn().IsMatch(text), $"{name} must not enable a TOFU probe itself.");
            Assert.DoesNotContain("AllowTofu = true", text, StringComparison.Ordinal);

            // (c): the shared probe is reached from exactly one file.
            if (!string.Equals(path, probeFile, StringComparison.Ordinal))
            {
                Assert.DoesNotContain("ServerProbeClient", text, StringComparison.Ordinal);
            }

            // (d): a key is stored only by ServerTrust.
            if (!string.Equals(name, "ServerTrust.cs", StringComparison.Ordinal))
            {
                Assert.False(StoreSave().IsMatch(text), $"{name} must not save a server key; only ServerTrust.ConfirmAsync may.");
            }
        }
    }

    [Fact]
    public void BrowserVault_ScopesTheSessionEntryBySelectedServer()
    {
        string vault = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "wasm", "Nx.Web", "Services", "BrowserSessionVault.cs"));

        Assert.Contains("selection.HostKey", vault, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"[Ss]tore\.SaveAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex StoreSave();

    [GeneratedRegex(@"AllowTofuProbe\s*=\s*true", RegexOptions.CultureInvariant)]
    private static partial Regex TofuProbeOn();

    private static IEnumerable<string> SessionLayerFiles()
    {
        foreach (string file in s_sessionCollaborators)
        {
            yield return Path.Combine(ViewModels, file);
        }

        yield return Path.Combine(ViewModels, "Screens", "MemberDialogGate.cs");
        foreach (string path in Directory.EnumerateFiles(Path.Combine(ViewModels, "Screens"), "Member*Dialog.cs"))
        {
            yield return path;
        }
    }

    private static IEnumerable<string> SourceFiles(string root)
        => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
