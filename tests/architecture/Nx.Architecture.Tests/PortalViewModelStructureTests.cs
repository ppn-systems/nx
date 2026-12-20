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
/// to the session layer, restore under the cross-tab lock, no TOFU probe in the browser).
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
    public void BrowserNeverProbesTofu()
    {
        string wasm = Path.Combine(RepositoryLayout.Root, "wasm");
        foreach (string path in SourceFiles(wasm))
        {
            Assert.False(TofuProbeOn().IsMatch(File.ReadAllText(path)), $"{Path.GetFileName(path)} must not enable a TOFU probe in the browser.");
        }

        foreach (string path in SourceFiles(ViewModels))
        {
            Assert.DoesNotContain("AllowTofu = true", File.ReadAllText(path), StringComparison.Ordinal);
        }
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
