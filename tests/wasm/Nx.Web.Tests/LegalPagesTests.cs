// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// The static Privacy Policy and Data Deletion Instructions pages, their deploy-time renderer, the service-worker
/// bypass and the portal links that open them.
/// </summary>
public sealed partial class LegalPagesTests
{
    private const string PrivacyPath = "privacy/index.html";
    private const string DeletionPath = "data-deletion/index.html";

    private static readonly string[] s_privacySections =
    [
        "scope", "roles", "organization-responsibilities", "data-we-process", "purposes", "platforms",
        "sharing-and-subprocessors", "international-transfers", "retention", "backups", "security",
        "breach-notification", "your-rights", "exercising-rights", "identity-verification", "children",
        "cookies-and-storage", "disclaimers", "governing-law", "changes", "contact",
    ];

    private static readonly string[] s_deletionSections =
    [
        "overview", "who-to-ask", "how-to-request", "what-to-include", "identity-verification", "what-happens",
        "timeframe", "confirmation", "backups-and-exceptions", "facebook-settings", "zalo-and-staff", "complaints", "contact",
    ];

    private static readonly string[] s_tokens =
    [
        "{{LEGAL_OPERATOR_NAME}}", "{{LEGAL_OPERATOR_ADDRESS}}", "{{LEGAL_CONTACT_EMAIL}}", "{{LEGAL_EFFECTIVE_DATE}}", "{{LEGAL_BACKUP_RETENTION}}",
    ];

    private const string MailtoAnchor = "<a href=\"mailto:{{LEGAL_CONTACT_EMAIL}}\">{{LEGAL_CONTACT_EMAIL}}</a>";

    [Theory]
    [InlineData(PrivacyPath)]
    [InlineData(DeletionPath)]
    public void LegalPages_BothFilesExist_AndDeclareEnglishHtml5(string relative)
    {
        Assert.True(File.Exists(PortalAssets.WwwrootPath(relative)), relative);
        string html = PortalAssets.ReadWwwroot(relative);

        Assert.StartsWith("<!DOCTYPE html>", html.TrimStart(), StringComparison.Ordinal);
        Assert.Contains("<html lang=\"en\">", html, StringComparison.Ordinal);
        Assert.Matches(@"<title>[^<]+</title>", html);
    }

    [Fact]
    public void PrivacyPage_ContainsEveryRequiredSectionWithBody() => AssertSections(PrivacyPath, s_privacySections);

    [Fact]
    public void DataDeletionPage_ContainsEveryRequiredSectionWithBody() => AssertSections(DeletionPath, s_deletionSections);

    [Theory]
    [InlineData(PrivacyPath)]
    [InlineData(DeletionPath)]
    public void LegalPages_ContainNoScriptStyleHandlerFormOrRemoteResource(string relative)
    {
        string html = PortalAssets.ReadWwwroot(relative);

        Assert.DoesNotMatch(@"(?i)<script", html);
        Assert.DoesNotMatch(@"(?i)<style", html);
        Assert.DoesNotMatch(@"(?i)\sstyle\s*=", html);
        Assert.DoesNotMatch(@"(?i)<[^>]*\son[a-z]+\s*=", html);
        Assert.DoesNotMatch(@"(?i)<form", html);
        Assert.DoesNotMatch(@"(?i)<iframe", html);
        Assert.DoesNotMatch(@"(?i)\ssrc\s*=\s*[""']?(https?:)?//", html);
        foreach (Match link in LinkElement().Matches(html))
        {
            string href = HrefAttribute().Match(link.Value).Groups[1].Value;
            Assert.True(href.StartsWith('/') && !href.StartsWith("//", StringComparison.Ordinal), "non same-origin <link>: " + link.Value);
        }

        Assert.Contains("<link rel=\"stylesheet\" href=\"/css/legal.css\">", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PrivacyPath)]
    [InlineData(DeletionPath)]
    public void LegalPages_SpellOutOrganizationInFull(string relative)
        => Assert.DoesNotMatch(@"\b" + "Or" + @"g\b", PortalAssets.ReadWwwroot(relative));

    [Theory]
    [InlineData(PrivacyPath)]
    [InlineData(DeletionPath)]
    public void LegalPages_ContainRequiredTokens_AndNoOtherTokens(string relative)
    {
        string html = PortalAssets.ReadWwwroot(relative);

        foreach (Match token in AnyToken().Matches(html))
        {
            Assert.Contains(token.Value, s_tokens);
        }

        foreach (string token in s_tokens)
        {
            Assert.Contains(token, html, StringComparison.Ordinal);
        }

        Assert.Contains(MailtoAnchor, html, StringComparison.Ordinal);
    }

    [Fact]
    public void PrivacyPage_StatesProtectiveAndStatutoryClauses()
    {
        string html = PortalAssets.ReadWwwroot(PrivacyPath);
        string[] phrases =
        [
            "data controller", "processor", "as is", "maximum extent permitted by applicable law", "Law 91/2025",
            "Decree 356/2025", "do not sell", "not directed to children", "end-to-end", "Socialist Republic of Vietnam",
        ];
        foreach (string phrase in phrases)
        {
            Assert.Contains(phrase, html, StringComparison.OrdinalIgnoreCase);
        }

        string deletion = PortalAssets.ReadWwwroot(DeletionPath);
        Assert.Contains("legal hold", deletion, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("anonymi", deletion, StringComparison.OrdinalIgnoreCase);

        foreach (string page in new[] { html, deletion })
        {
            string withoutToken = page.Replace("{{LEGAL_BACKUP_RETENTION}}", string.Empty, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\b\d+\s*(hours?|days?)\b", withoutToken);
        }
    }

    [Fact]
    public void LegalPages_SayWhatFilesARecordKeeps_AndWhatNxDoesNotEncrypt()
    {
        string privacy = PortalAssets.ReadWwwroot(PrivacyPath);
        string deletion = PortalAssets.ReadWwwroot(DeletionPath);

        Assert.All(
            (string[])[privacy, deletion],
            static page => Assert.Contains("accidents and occupational disease are sensitive personal data", page, StringComparison.Ordinal));
        Assert.Contains("private object storage", deletion, StringComparison.Ordinal);
        Assert.Contains("Erasure removes the CVs among them once a leaving date is set, and no other file", deletion, StringComparison.Ordinal);
        Assert.Contains("The Service does not itself encrypt other stored data, and stored files in particular", privacy, StringComparison.Ordinal);
        Assert.DoesNotContain("and encryption of stored data", privacy, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Resources/Strings.resx", "tệp")]
    [InlineData("Resources/Strings.en.resx", "file")]
    public void TheDeletionQuestions_AndTheEraseAndMergeDialogs_SpeakOfTheFiles(string resources, string word)
    {
        ArgumentNullException.ThrowIfNull(resources);
        XElement root = XDocument.Parse(PortalAssets.ReadSource(resources)).Root!;

        foreach (string key in new[] { "Staff_Delete_Question", "Staff_DeleteRow_FilesStay", "Dsr_Erase_Effect_StaffFiles", "Merge_Error_Conflict" })
        {
            string text = root.Elements("data").Single(e => (string?)e.Attribute("name") == key).Element("value")!.Value;
            Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void LegalPages_SayWhatBecomesOfAnEmploymentRecord()
    {
        string privacy = PortalAssets.ReadWwwroot(PrivacyPath);
        string deletion = PortalAssets.ReadWwwroot(DeletionPath);

        Assert.Contains("whether or not the Organization has created an account", privacy, StringComparison.Ordinal);
        Assert.DoesNotContain("available only to Staff whose accounts", privacy, StringComparison.Ordinal);
        Assert.DoesNotContain("does not seek sensitive data.", privacy, StringComparison.Ordinal);
        Assert.Contains("health data, which is sensitive personal data", privacy, StringComparison.Ordinal);
        Assert.Contains("keeping the Organization&rsquo;s employment records", privacy, StringComparison.Ordinal);
        Assert.Contains("not deleted with the account", deletion, StringComparison.Ordinal);
        Assert.DoesNotContain("Staff member with an Nx account", deletion, StringComparison.Ordinal);
        Assert.All(
            (string[])[privacy, deletion],
            static page => Assert.Contains("A deleted employment record is not among them", page, StringComparison.Ordinal));
    }

    [Fact]
    public void RenderScript_ReplacesEveryToken_WithEscapedValues()
    {
        using TempSite site = TempSite.Create();
        Dictionary<string, string> env = new()
        {
            ["ADMIN_LEGAL_OPERATOR_NAME"] = "Acme & <b>Co</b>",
            ["ADMIN_LEGAL_OPERATOR_ADDRESS"] = "1 Example Street",
            ["ADMIN_LEGAL_CONTACT_EMAIL"] = "privacy@example.test",
            ["ADMIN_LEGAL_EFFECTIVE_DATE"] = "2026-12-21",
            ["ADMIN_LEGAL_BACKUP_RETENTION"] = "about 35 days",
        };

        ScriptResult result = site.Render(env);

        Assert.True(result.ExitCode == 0, result.StdErr);
        foreach (string relative in new[] { PrivacyPath, DeletionPath })
        {
            string html = site.Read(relative);
            Assert.DoesNotContain("{{", html, StringComparison.Ordinal);
            Assert.Contains("Acme &amp; &lt;b&gt;Co&lt;/b&gt;", html, StringComparison.Ordinal);
            Assert.Contains("href=\"mailto:privacy@example.test\"", html, StringComparison.Ordinal);
            Assert.Contains(">privacy@example.test</a>", html, StringComparison.Ordinal);
            Assert.Contains("2026-12-21", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RenderScript_WithNothingSet_UsesFallbacksAndWarns()
    {
        using TempSite site = TempSite.Create();

        ScriptResult result = site.Render(new Dictionary<string, string>());

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.Contains("WARN: ADMIN_LEGAL_CONTACT_EMAIL", result.StdErr, StringComparison.Ordinal);
        foreach (string relative in new[] { PrivacyPath, DeletionPath })
        {
            string html = site.Read(relative);
            Assert.DoesNotContain("{{", html, StringComparison.Ordinal);
            Assert.DoesNotContain("mailto:", html, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("ADMIN_LEGAL_CONTACT_EMAIL", "not-an-email")]
    [InlineData("ADMIN_LEGAL_EFFECTIVE_DATE", "2026-13-40")]
    [InlineData("ADMIN_LEGAL_OPERATOR_NAME", "first line\nsecond line")]
    public void RenderScript_RejectsMalformedValues(string variable, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string firstLine = value.Split('\n')[0];
        using TempSite site = TempSite.Create();

        ScriptResult result = site.Render(new Dictionary<string, string> { [variable] = value });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("ERROR: " + variable, result.StdErr, StringComparison.Ordinal);
        Assert.DoesNotContain(firstLine, result.StdErr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("  \t ")]
    public void RenderScript_TrimsWhiteSpaceAtBothEndsOfEveryValue(string padding)
    {
        using TempSite site = TempSite.Create();
        Dictionary<string, string> env = new()
        {
            ["ADMIN_LEGAL_OPERATOR_NAME"] = padding + "Example Operator" + padding,
            ["ADMIN_LEGAL_OPERATOR_ADDRESS"] = padding + "1 Example Street" + padding,
            ["ADMIN_LEGAL_CONTACT_EMAIL"] = padding + "privacy@example.test" + padding,
            ["ADMIN_LEGAL_EFFECTIVE_DATE"] = padding + "2001-02-03" + padding,
            ["ADMIN_LEGAL_BACKUP_RETENTION"] = padding + "about 35 days" + padding,
        };

        ScriptResult result = site.Render(env);

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.DoesNotContain("WARN:", result.StdErr, StringComparison.Ordinal);

        // Rendering with the clean values must give the same bytes.
        using TempSite clean = TempSite.Create();
        Assert.Equal(0, clean.Render(env.ToDictionary(pair => pair.Key, pair => pair.Value.Trim())).ExitCode);
        foreach (string relative in new[] { PrivacyPath, DeletionPath })
        {
            Assert.Equal(clean.Read(relative), site.Read(relative));
        }

        Assert.Contains("href=\"mailto:privacy@example.test\"", site.Read(PrivacyPath), StringComparison.Ordinal);
    }

    [Fact]
    public void RenderScript_TreatsWhiteSpaceOnlyAsUnset()
    {
        string[] names =
        [
            "ADMIN_LEGAL_OPERATOR_NAME", "ADMIN_LEGAL_OPERATOR_ADDRESS", "ADMIN_LEGAL_CONTACT_EMAIL",
            "ADMIN_LEGAL_EFFECTIVE_DATE", "ADMIN_LEGAL_BACKUP_RETENTION",
        ];
        using TempSite site = TempSite.Create();
        using TempSite unset = TempSite.Create();

        ScriptResult result = site.Render(names.ToDictionary(name => name, _ => " \r\n\t\n"));

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.Equal(0, unset.Render(new Dictionary<string, string>()).ExitCode);
        foreach (string name in names)
        {
            Assert.Contains("WARN: " + name, result.StdErr, StringComparison.Ordinal);
        }

        foreach (string relative in new[] { PrivacyPath, DeletionPath })
        {
            Assert.Equal(unset.Read(relative), site.Read(relative));
        }
    }

    [Theory]
    [InlineData("a@example.test\nsecond@example.test")]
    [InlineData("a@example.test\r\nsecond@example.test\n")]
    public void RenderScript_RefusesAnEmailWithALineBreakInside_AndSaysWhy(string value)
    {
        using TempSite site = TempSite.Create();

        ScriptResult result = site.Render(new Dictionary<string, string> { ["ADMIN_LEGAL_CONTACT_EMAIL"] = value });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("ERROR: ADMIN_LEGAL_CONTACT_EMAIL is invalid (control characters are not allowed)", result.StdErr, StringComparison.Ordinal);
        Assert.DoesNotContain("example.test", result.StdErr + result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderScript_IsIdempotent()
    {
        using TempSite site = TempSite.Create();
        Dictionary<string, string> env = new() { ["ADMIN_LEGAL_CONTACT_EMAIL"] = "privacy@example.test" };

        Assert.Equal(0, site.Render(env).ExitCode);
        string privacy = site.Read(PrivacyPath);
        string deletion = site.Read(DeletionPath);

        Assert.Equal(0, site.Render(env).ExitCode);
        Assert.Equal(privacy, site.Read(PrivacyPath));
        Assert.Equal(deletion, site.Read(DeletionPath));
    }

    [Fact]
    public void ServiceWorker_BypassesLegalPages_AndExcludesThemFromManifest()
    {
        string js = PortalAssets.ReadWwwroot("service-worker.published.js");
        Match legal = LegalPagesConstant().Match(js);
        Match notAssets = NotAssetsConstant().Match(js);

        Assert.True(legal.Success, "LEGAL_PAGES not found");
        Assert.True(notAssets.Success, "NOT_ASSETS not found");
        Assert.Contains("privacy|data-deletion", notAssets.Groups[1].Value, StringComparison.Ordinal);

        int guard = js.IndexOf("LEGAL_PAGES.test(path)", StringComparison.Ordinal);
        int navigate = js.IndexOf("request.mode === 'navigate'", StringComparison.Ordinal);
        Assert.True(guard >= 0 && navigate > guard, "the legal-page guard must come before the navigate branch");
        Assert.Matches(@"LEGAL_PAGES\.test\(path\)\)\s*\{\s*return;", js);
        Assert.True(int.Parse(RevisionConstant().Match(js).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 3);

        Regex bypass = new(legal.Groups[1].Value);
        foreach (string hit in new[] { "privacy/", "privacy/index.html", "data-deletion/" })
        {
            Assert.Matches(bypass, hit);
        }

        foreach (string miss in new[] { "css/legal.css", "privacy-other/", "privacyx" })
        {
            Assert.DoesNotMatch(bypass, miss);
        }

        Regex excluded = new(notAssets.Groups[1].Value);
        Assert.Matches(excluded, "privacy/index.html");
        Assert.Matches(excluded, "data-deletion/index.html");
        Assert.DoesNotMatch(excluded, "css/legal.css");
        Assert.DoesNotMatch(excluded, "index.html");
    }

    [Fact]
    public void FooterLinks_ArePresentInSignInChooseServerTrustAndLayout()
    {
        string links = PortalAssets.ReadSource("Components/LegalLinks.razor");
        foreach (string href in new[] { "privacy/", "data-deletion/" })
        {
            Match anchor = Regex.Match(links, "<a [^>]*href=\"" + Regex.Escape(href) + "\"[^>]*>");
            Assert.True(anchor.Success, href);
            Assert.Contains("target=\"_blank\"", anchor.Value, StringComparison.Ordinal);
            Assert.Contains("rel=\"noopener noreferrer\"", anchor.Value, StringComparison.Ordinal);
        }

        foreach (string file in new[] { "LoginForm", "ServerChoiceForm", "ServerTrustForm", "MainLayout" })
        {
            Assert.Contains("<LegalLinks", PortalAssets.ReadSource("Layout/" + file + ".razor"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Headers_KeepCspAndDoNotNoindexLegalPages()
    {
        string headers = PortalAssets.ReadWwwroot("_headers").Replace("\r\n", "\n", StringComparison.Ordinal);

        foreach (string path in new[] { "/privacy/", "/data-deletion/" })
        {
            Assert.Matches(@"(?m)^" + Regex.Escape(path) + @"\n  Cache-Control: no-cache$", headers);
        }

        Assert.Contains("  Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'", headers, StringComparison.Ordinal);
        Assert.DoesNotContain("noindex", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("X-Robots-Tag", headers, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertSections(string relative, string[] sections)
    {
        string html = PortalAssets.ReadWwwroot(relative);
        foreach (string id in sections)
        {
            int start = html.IndexOf("<h2 id=\"" + id + "\">", StringComparison.Ordinal);
            Assert.True(start >= 0, "missing section " + id);
            int next = html.IndexOf("<h2", start + 1, StringComparison.Ordinal);
            string body = next < 0 ? html[start..] : html[start..next];
            bool hasText = BlockElement().Matches(body)
                .Any(block => !string.IsNullOrWhiteSpace(AnyTag().Replace(block.Value, string.Empty)));
            Assert.True(hasText, "section " + id + " has no paragraph or list item with text");
        }
    }

    [GeneratedRegex(@"href\s*=\s*""([^""]*)""")]
    private static partial Regex HrefAttribute();

    [GeneratedRegex(@"const REVISION = (\d+);")]
    private static partial Regex RevisionConstant();

    [GeneratedRegex(@"<(p|li)[ >].*?</\1>", RegexOptions.Singleline)]
    private static partial Regex BlockElement();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"<link[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkElement();

    [GeneratedRegex(@"\{\{[^}]*\}\}")]
    private static partial Regex AnyToken();

    [GeneratedRegex(@"const LEGAL_PAGES = /(.*)/;")]
    private static partial Regex LegalPagesConstant();

    [GeneratedRegex(@"const NOT_ASSETS = /(.*)/;")]
    private static partial Regex NotAssetsConstant();

    private sealed record ScriptResult(int ExitCode, string StdOut, string StdErr);

    private sealed class TempSite : IDisposable
    {
        private readonly string _directory;
        private readonly string _script;

        private TempSite(string directory, string script)
        {
            _directory = directory;
            _script = script;
        }

        public static TempSite Create()
        {
            string directory = Path.Combine(Path.GetTempPath(), "nx-legal-" + Guid.NewGuid().ToString("N"));
            foreach (string relative in new[] { PrivacyPath, DeletionPath, "css/legal.css" })
            {
                string target = Path.Combine(directory, relative);
                _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(PortalAssets.WwwrootPath(relative), target);
            }

            // A checkout with CRLF line endings must not break bash: normalise the copy.
            string script = Path.Combine(directory, "render-legal-pages.sh");
            string text = PortalAssets.ReadSource("deploy/render-legal-pages.sh").Replace("\r\n", "\n", StringComparison.Ordinal);
            File.WriteAllText(script, text);
            return new TempSite(directory, script);
        }

        public string Read(string relative) => File.ReadAllText(Path.Combine(_directory, relative));

        public ScriptResult Render(IDictionary<string, string> environment)
        {
            ProcessStartInfo start = new(FindBash())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(_script.Replace('\\', '/'));
            start.ArgumentList.Add(_directory.Replace('\\', '/'));
            foreach (string name in new[] { "ADMIN_LEGAL_OPERATOR_NAME", "ADMIN_LEGAL_OPERATOR_ADDRESS", "ADMIN_LEGAL_CONTACT_EMAIL", "ADMIN_LEGAL_EFFECTIVE_DATE", "ADMIN_LEGAL_BACKUP_RETENTION" })
            {
                _ = start.Environment.Remove(name);
            }

            foreach (KeyValuePair<string, string> pair in environment)
            {
                start.Environment[pair.Key] = pair.Value;
            }

            using Process process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("render-legal-pages.sh did not finish in 30 s");
            }

            return new ScriptResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static string FindBash()
        {
            if (!OperatingSystem.IsWindows())
            {
                return "bash";
            }

            // On Windows System32\bash.exe is the WSL launcher; use the Git for Windows bash instead.
            string[] roots = [Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)"];
            foreach (string root in roots)
            {
                foreach (string relative in new[] { @"Git\bin\bash.exe", @"Git\usr\bin\bash.exe" })
                {
                    string candidate = Path.Combine(root, relative);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return "bash";
        }
    }
}
