// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// Keeps the portal compatible with its strict Content-Security-Policy: same-origin styles only, no inline style,
/// no inline script, no third-party host.
/// </summary>
public sealed partial class CspGuardTests
{
    [Fact]
    public void NoInlineStyleAttribute_InWwwrootOrRazor()
    {
        foreach (string file in PortalAssets.RazorFiles().Concat(PortalAssets.WwwrootFiles("*.html")))
        {
            string? hit = PortalAssets.FirstMatch(file, File.ReadAllText(file), @"\sstyle\s*=");
            Assert.True(hit is null, "inline style attribute: " + hit);
        }
    }

    [Fact]
    public void NoInlineStyleOrScriptElement_InIndexHtml()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        foreach (Match script in ScriptTag().Matches(html))
        {
            Assert.Contains("src=", script.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoInlineEventHandlerAttributes_InIndexHtml()
    {
        string html = PortalAssets.ReadWwwroot("index.html");

        Assert.DoesNotMatch(@"\son[a-z]+\s*=", html);
    }

    [Fact]
    public void Css_HasNoRemoteImportsOrFonts()
    {
        foreach (string file in PortalAssets.WwwrootFiles("*.css"))
        {
            string css = File.ReadAllText(file);
            Assert.True(PortalAssets.FirstMatch(file, css, @"url\(\s*[""']?(https?:)?//") is null, "remote url() in " + file);
            Assert.True(PortalAssets.FirstMatch(file, css, @"@import\s+(url\()?\s*[""']?(https?:)?//") is null, "remote @import in " + file);
            Assert.True(PortalAssets.FirstMatch(file, css, @"@font-face") is null, "@font-face in " + file);
            Assert.True(PortalAssets.FirstMatch(file, css, @"url\(\s*[""']?data:") is null, "data: url in " + file);
        }
    }

    [Fact]
    public void Headers_CspKeepsSameOriginStyleAndNoUnsafeInline()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");

        Assert.Contains("style-src 'self';", headers, StringComparison.Ordinal);
        Assert.Contains("img-src 'self' data:", headers, StringComparison.Ordinal);
        Assert.Contains("manifest-src 'self'", headers, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", headers, StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_ConnectSrc_AllowsSelfAnyWssAndLoopbackWebSocket()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");
        Match directive = ConnectSrcDirective().Match(headers);

        Assert.True(directive.Success, "connect-src directive missing");
        string[] tokens = directive.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(s_allowedConnectSources, tokens.OrderBy(t => t, StringComparer.Ordinal));
    }

    [Fact]
    public void Headers_ConnectSrc_IsExactlyTheDecidedString()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");
        Match directive = ConnectSrcDirective().Match(headers);

        Assert.True(directive.Success, "connect-src directive missing");
        Assert.Equal("connect-src 'self' wss: ws://localhost:*", directive.Value.TrimEnd());
        Assert.DoesNotContain("http:", directive.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("https:", directive.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(" * ", directive.Value + " ", StringComparison.Ordinal);
        Assert.DoesNotContain(" ws: ", directive.Value + " ", StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_OtherDirectivesUnchanged()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");

        Assert.Contains(
            "Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'",
            headers,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_CspHasFormActionSelfAndFrameAncestorsNone()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");

        Assert.Contains("form-action 'self'", headers, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", headers, StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_HasPermissionsPolicyAndCrossOriginIsolation()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");

        Assert.Contains("Permissions-Policy:", headers, StringComparison.Ordinal);
        Assert.Contains("Cross-Origin-Opener-Policy: same-origin", headers, StringComparison.Ordinal);
        Assert.Contains("Cross-Origin-Resource-Policy: same-origin", headers, StringComparison.Ordinal);
        Assert.Contains("X-Content-Type-Options: nosniff", headers, StringComparison.Ordinal);
        Assert.Contains("Referrer-Policy: no-referrer", headers, StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_CspStillAllowsWasmCompilationOnly()
    {
        string headers = PortalAssets.ReadWwwroot("_headers");

        Assert.Contains("script-src 'self' 'wasm-unsafe-eval'", headers, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-eval'", headers, StringComparison.Ordinal);
    }

    [Fact]
    public void NoThirdPartyHostsInWwwroot()
    {
        foreach (string name in new[] { "index.html", "manifest.webmanifest" })
        {
            string text = PortalAssets.ReadWwwroot(name);
            foreach (Match m in HostPattern().Matches(text))
            {
                Assert.StartsWith("localhost", m.Groups[1].Value, StringComparison.Ordinal);
            }
        }
    }

    private static readonly string[] s_allowedConnectSources = ["'self'", "ws://localhost:*", "wss:"];

    [GeneratedRegex(@"connect-src ([^;\r\n]*)")]
    private static partial Regex ConnectSrcDirective();

    [GeneratedRegex(@"<script\b[^>]*>")]
    private static partial Regex ScriptTag();

    [GeneratedRegex(@"https?://([^/""'\s]+)")]
    private static partial Regex HostPattern();

    [Fact]
    public void PortalSources_NeverRenderTextAsMarkup()
    {
        string[] files = [.. PortalAssets.WasmSourceFiles()];

        // Positive control: the scan covers both portal projects, and the pattern finds what it forbids.
        Assert.Contains(files, static f => f.EndsWith(Path.Combine("wasm", "Nx.Web", "App.razor"), StringComparison.Ordinal));
        Assert.Contains(files, static f => f.Contains(Path.Combine("wasm", "Nx.Web.ViewModels", string.Empty), StringComparison.Ordinal));
        Assert.NotNull(PortalAssets.FirstMatch(files[0], "@((MarkupString)text)", MarkupPattern));
        Assert.NotNull(PortalAssets.FirstMatch(files[0], "builder.AddMarkupContent(0, text);", MarkupPattern));

        foreach (string file in files)
        {
            string? hit = PortalAssets.FirstMatch(file, File.ReadAllText(file), MarkupPattern);
            Assert.True(hit is null, hit);
        }
    }

    private const string MarkupPattern = @"\bMarkupString\b|\bAddMarkupContent\b";
}
