// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the split of the admin portal view models: a session facade over narrow collaborators, a members screen
/// over one view model per dialog, and the browser-side security invariants (vault writes confined
/// to the session layer, restore under the cross-tab lock, a confirmed-only TOFU probe in the browser).
/// </summary>
public sealed partial class PortalViewModelStructureTests
{
    private static readonly string[] s_portalFiles =
    [
        "Session/AdminSession.cs",
        "Session/SessionTransport.cs",
        "Session/SessionConnector.cs",
        "Session/SessionVaultKeeper.cs",
        "Session/SessionRestorer.cs",
        "Session/ReconnectLoop.cs",
        "Session/PendingSignIn.cs",
        "Screens/MembersScreen.cs",
        "Screens/MemberDialogGate.cs",
        "Screens/MemberDialogOutcome.cs",
        "Screens/MemberProvisionDialog.cs",
        "Screens/MemberRoleAssignmentDialog.cs",
        "Screens/MemberLockDialog.cs",
        "Screens/MemberEditDialog.cs",
        "Screens/MemberPasswordResetDialog.cs",
        "Screens/MemberExportDialog.cs",
        "Screens/MemberEraseDialog.cs",
    ];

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
    public void PortalViewModelFiles_Exist()
    {
        foreach (string file in s_portalFiles)
        {
            Assert.True(File.Exists(Path.Combine(ViewModels, file)), $"{file} must exist.");
        }
    }

    [Fact]
    public void SessionCollaborators_UseNoBrowserStorageOrLogging()
    {
        foreach (string path in NewPortalFiles())
        {
            string text = File.ReadAllText(path);
            foreach (string token in s_browserOrLoggingTokens)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{Path.GetFileName(path)} must not contain '{token}'.");
            }
        }
    }

    [Fact]
    public void VaultAccess_IsConfinedToTheSessionLayer()
    {
        string[] allowed = ["AdminSession.cs", "SessionVaultKeeper.cs", "SessionRestorer.cs", "ISessionVault.cs"];
        foreach (string path in SourceFiles(ViewModels))
        {
            string name = Path.GetFileName(path);
            string text = File.ReadAllText(path);
            if (text.Contains("ISessionVault", StringComparison.Ordinal))
            {
                Assert.True(allowed.Contains(name, StringComparer.Ordinal), $"{name} must not touch ISessionVault.");
            }

            if (text.Contains(".WriteAsync(", StringComparison.Ordinal))
            {
                Assert.Equal("SessionVaultKeeper.cs", name);
            }
        }
    }

    [Fact]
    public void RestoreRunsInsideTheCrossTabLock()
    {
        foreach (string path in SourceFiles(ViewModels))
        {
            string name = Path.GetFileName(path);
            if (File.ReadAllText(path).Contains("RunExclusiveAsync(", StringComparison.Ordinal))
            {
                Assert.True(name is "SessionRestorer.cs" or "SessionVaultKeeper.cs" or "ICrossTabLock.cs", $"{name} must not take the cross-tab lock.");
            }
        }

        string restorer = File.ReadAllText(Path.Combine(ViewModels, "Session", "SessionRestorer.cs"));
        Assert.Contains("ReadForRestoreAsync", restorer, StringComparison.Ordinal);
        Assert.Contains("AuthenticateSessionAsync", restorer, StringComparison.Ordinal);
        Assert.Contains("RunExclusiveAsync(", restorer, StringComparison.Ordinal);
    }

    [Fact]
    public void BrowserTofuIsConfirmedAndNeverPersistsSilently()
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

        Assert.Contains("ServerProbeClient", File.ReadAllText(probeFile), StringComparison.Ordinal);

        string trust = File.ReadAllText(Path.Combine(ViewModels, "Session", "ServerTrust.cs"));
        Assert.Equal(1, trust.Split(".SaveAsync(").Length - 1);
        int confirm = trust.IndexOf("public async Task ConfirmAsync", StringComparison.Ordinal);
        int decline = trust.IndexOf("public void Decline", StringComparison.Ordinal);
        int save = trust.IndexOf(".SaveAsync(", StringComparison.Ordinal);
        Assert.True(confirm >= 0 && decline > confirm && save > confirm && save < decline, "SaveAsync must be called only inside ServerTrust.ConfirmAsync.");

        // (e): the real connection is always pinned.
        string factory = File.ReadAllText(Path.Combine(wasm, "Nx.Web", "Services", "SocketSessionFactory.cs"));
        Assert.Contains("AllowTofuProbe = false", factory, StringComparison.Ordinal);

        // (f): the stored server key is written only by setServerKey.
        string script = File.ReadAllText(Path.Combine(wasm, "Nx.Web", "wwwroot", "js", "session.js"));
        int setStart = script.IndexOf("setServerKey: function", StringComparison.Ordinal);
        int setEnd = script.IndexOf("removeServerKey: function", StringComparison.Ordinal);
        Assert.True(setStart >= 0 && setEnd > setStart, "session.js must define setServerKey before removeServerKey.");
        string outside = script[..setStart] + script[setEnd..];
        Assert.DoesNotContain("set(local(), SERVER_KEY_PREFIX", outside, StringComparison.Ordinal);
        Assert.Contains("set(local(), SERVER_KEY_PREFIX", script[setStart..setEnd], StringComparison.Ordinal);
    }

    [Fact]
    public void ServerAddressUsesSharedNormalizer()
    {
        string wasm = Path.Combine(RepositoryLayout.Root, "wasm");
        string[] allowed = ["ServerSelection.cs", "ServerOptions.cs"];
        foreach (string path in SourceFiles(wasm))
        {
            string name = Path.GetFileName(path);
            if (File.ReadAllText(path).Contains("ServerEndpointNormalizer", StringComparison.Ordinal))
            {
                Assert.True(allowed.Contains(name, StringComparer.Ordinal), $"{name} must not reference ServerEndpointNormalizer.");
            }
        }

        string selection = File.ReadAllText(Path.Combine(ViewModels, "Configuration", "ServerSelection.cs"));
        Assert.Contains("ServerEndpointNormalizer", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("Uri.TryCreate(", selection, StringComparison.Ordinal);
    }

    [Fact]
    public void FactoryAndVaultFollowSelection()
    {
        string services = Path.Combine(RepositoryLayout.Root, "wasm", "Nx.Web", "Services");
        string factory = File.ReadAllText(Path.Combine(services, "SocketSessionFactory.cs"));
        string vault = File.ReadAllText(Path.Combine(services, "BrowserSessionVault.cs"));
        string trust = File.ReadAllText(Path.Combine(ViewModels, "Session", "ServerTrust.cs"));

        Assert.Contains("selection.WebSocketUri", factory, StringComparison.Ordinal);
        Assert.DoesNotContain("GetWebSocketUri(", factory, StringComparison.Ordinal);
        Assert.Contains("selection.HostKey", vault, StringComparison.Ordinal);
        Assert.Contains("_selection.HostKey", trust, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflowOpensConnectSrcToWssOnly()
    {
        string workflow = File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "deploy-admin.yml"));

        Assert.Contains("connect-src 'self' wss:", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("sed -i \"s|ws://localhost:\\*|${origin}|\"", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflowValidatesPortalVariablesOnlyWhenSet()
    {
        string workflow = File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "deploy-admin.yml"));

        Assert.Contains("if [ -n \"${ADMIN_WEBSOCKET_URL:-}\" ]", workflow, StringComparison.Ordinal);
        Assert.Contains("if [ -n \"${ADMIN_SERVER_PUBLIC_KEY:-}\" ]", workflow, StringComparison.Ordinal);
        Assert.Contains("^[0-9a-fA-F]{64}$", workflow, StringComparison.Ordinal);
        Assert.Contains("^wss://[A-Za-z0-9.-]+(:[0-9]{1,5})?(/[^[:space:]*]*)?$", workflow, StringComparison.Ordinal);
        Assert.Contains(".Server.WebSocketUrl | (. == \"\"", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void NewPortalTypes_HaveNoNxOrCorePrefix()
    {
        foreach (string path in NewPortalFiles())
        {
            foreach (Match match in TypeDeclaration().Matches(File.ReadAllText(path)))
            {
                string name = match.Groups["name"].Value;
                Assert.False(name.StartsWith("Nx", StringComparison.Ordinal) || name.StartsWith("Core", StringComparison.Ordinal), $"{name} must not start with Nx or Core.");
            }
        }
    }

    [Fact]
    public void MemberDialogs_ShareTheGatePipeline()
    {
        string screens = Path.Combine(ViewModels, "Screens");
        string[] dialogs = [.. Directory.EnumerateFiles(screens, "Member*Dialog.cs")];
        Assert.NotEmpty(dialogs);
        foreach (string path in dialogs)
        {
            string source = File.ReadAllText(path);
            Assert.Contains("SendAsync(", source, StringComparison.Ordinal);
            foreach (string forbidden in new[] { "TryBegin(", "IsTransport(", ".End()" })
            {
                Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
            }
        }

        string gate = File.ReadAllText(Path.Combine(screens, "MemberDialogGate.cs"));
        Assert.Equal(1, Regex.Count(gate, Regex.Escape("IsTransport("), RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(gate, Regex.Escape("ScreenErrors.Network"), RegexOptions.CultureInvariant));
    }

    [GeneratedRegex(@"[Ss]tore\.SaveAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex StoreSave();

    [GeneratedRegex(@"AllowTofuProbe\s*=\s*true", RegexOptions.CultureInvariant)]
    private static partial Regex TofuProbeOn();

    [GeneratedRegex(@"\b(?:public|internal)\s+(?:sealed\s+)?(?:class|record\s+struct|static\s+class)\s+(?<name>[A-Za-z0-9_]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TypeDeclaration();

    private static IEnumerable<string> NewPortalFiles()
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
