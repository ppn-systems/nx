// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nx.Setup;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class SetupEngineTests
{
    [Fact]
    public void SetupCommandOptions_ParsesInstallApplyStagedAndUninstallFlags()
    {
        SetupCommandOptions install = SetupCommandOptions.Parse(
            ["--install", "--silent", "--no-launch", "--install-dir", "C:\\Apps\\STO"],
            "C:\\Default");
        Assert.Equal(SetupMode.Install, install.Mode);
        Assert.True(install.Silent);
        Assert.False(install.LaunchAfter);
        Assert.Equal("C:\\Apps\\STO", install.InstallDir);
        Assert.False(install.Confirmed);

        SetupCommandOptions staged = SetupCommandOptions.Parse(
            ["--apply-staged", "--staged-zip", "C:\\tmp\\u.zip", "--wait-pid", "4321", "--version", "2.0.0"],
            "C:\\Default");
        Assert.Equal(SetupMode.ApplyStaged, staged.Mode);
        Assert.Equal("C:\\tmp\\u.zip", staged.StagedZipPath);
        Assert.Equal(4321, staged.WaitPid);
        Assert.Equal("2.0.0", staged.TargetVersion);

        SetupCommandOptions uninstall = SetupCommandOptions.Parse(
            ["--uninstall", "--confirmed"],
            "C:\\Default");
        Assert.Equal(SetupMode.Uninstall, uninstall.Mode);
        Assert.False(uninstall.LaunchAfter);
        Assert.True(uninstall.Confirmed);

        string machineDir = InstallLayout.GetMachineInstallDirectory("Nx");
        Assert.EndsWith("Nx", machineDir, StringComparison.Ordinal);
        Assert.True(InstallLayout.IsUnderProgramFiles(machineDir));
        Assert.False(InstallLayout.IsUnderProgramFiles(InstallLayout.GetDefaultInstallDirectory("Nx")));
        Assert.NotEqual(
            InstallLayout.GetStartMenuShortcutPath("Nx", allUsers: false),
            InstallLayout.GetStartMenuShortcutPath("Nx", allUsers: true));

        SetupInstallPlan machinePlan = new(
            machineDir,
            new AvailableReleaseOption("1.2.3", "stable", IsPrerelease: false, "https://example.invalid", new ReleaseArtifactEntry()),
            CreateDesktopShortcut: true,
            CreateStartMenuShortcut: false,
            RegisterWindowsStartup: true,
            MachineScope: true);
        string resumeArgs = WindowsElevation.BuildResumePlanArguments(machinePlan, SetupLanguage.English);
        SetupCommandOptions resumed = SetupCommandOptions.Parse(
            [
                "--resume-plan",
                "--install-dir",
                machineDir,
                "--version",
                "1.2.3",
                "--lang",
                "en",
                "--machine-scope",
                "1",
                "--desktop-shortcut",
                "1",
                "--start-menu-shortcut",
                "0",
                "--startup",
                "1",
            ],
            "C:\\Default");
        Assert.Contains("--resume-plan", resumeArgs, StringComparison.Ordinal);
        Assert.Equal(SetupMode.ResumePlan, resumed.Mode);
        Assert.Equal(machineDir, resumed.InstallDir);
        Assert.Equal("1.2.3", resumed.TargetVersion);
        Assert.Equal(SetupLanguage.English, resumed.Language);
        Assert.True(resumed.MachineScope);
        Assert.True(resumed.CreateDesktopShortcut);
        Assert.False(resumed.CreateStartMenuShortcut);
        Assert.True(resumed.RegisterWindowsStartup);
        Assert.True(resumed.InstallDirExplicit);
    }

    [Fact]
    public void InstallLayoutColorParserAndSetupStrings_ProduceDeterministicValues()
    {
        string defaultDir = InstallLayout.GetDefaultInstallDirectory("STO");
        Assert.EndsWith(Path.Combine("Programs", "STO"), defaultDir, StringComparison.Ordinal);
        Assert.Equal("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PPNSystems.sto", InstallLayout.GetUninstallRegistryKeyPath("sto"));
        Assert.Equal("Local\\PPNSystems.Setup.sto", InstallLayout.GetSetupMutexName("sto"));
        Assert.EndsWith(".extract", InstallLayout.GetExtractDirectory(defaultDir), StringComparison.Ordinal);
        Assert.EndsWith("STO.Chat.cmd", InstallLayout.GetWindowsStartupFilePath("STO.Chat.cmd"), StringComparison.Ordinal);

        uint parsed = Win32ColorParser.ParseColorRef("#255d52", fallbackColorRef: 0);
        Assert.Equal(0x00525D25u, parsed);

        Assert.True(SetupStrings.IsVietnameseLanguage(0x042A));
        Assert.False(SetupStrings.IsVietnameseLanguage(0x0409));

        string formattedNotFound = SetupStrings.FormatError(new HttpRequestException("raw", inner: null, HttpStatusCode.NotFound), "Nx");
        Assert.DoesNotContain("net_http_message_", formattedNotFound, StringComparison.Ordinal);
        Assert.Contains("404", formattedNotFound, StringComparison.Ordinal);

        string formattedMissingBrand = SetupStrings.FormatError(new BrandPackageNotFoundException("missing"), "STO");
        Assert.Contains("STO", formattedMissingBrand, StringComparison.Ordinal);

        Assert.True(SetupInstallPlan.TryValidateInstallDirectory(
            "D:\\Apps\\STO",
            "C:\\Users\\Test\\AppData\\Local\\STO\\Chat",
            SetupLanguage.Vietnamese,
            out string normalizedDir,
            out _));
        Assert.Equal("D:\\Apps\\STO", normalizedDir);

        Assert.False(SetupInstallPlan.TryValidateInstallDirectory(
            "C:\\",
            "C:\\Users\\Test\\AppData\\Local\\STO\\Chat",
            SetupLanguage.Vietnamese,
            out _,
            out _));

        Assert.False(SetupInstallPlan.TryValidateInstallDirectory(
            "C:\\Users\\Test\\AppData\\Local\\STO\\Chat",
            "C:\\Users\\Test\\AppData\\Local\\STO\\Chat",
            SetupLanguage.English,
            out _,
            out _));

        string termsVi = SetupStrings.GetTermsAndPrivacyText("STO", "STO", SetupLanguage.Vietnamese, "Chat");
        Assert.Contains("STO", termsVi, StringComparison.Ordinal);
        Assert.Contains("\r\n", termsVi, StringComparison.Ordinal);
        string termsEn = SetupStrings.GetTermsAndPrivacyText("STO", "STO", SetupLanguage.English, "Chat");
        Assert.Contains("SOFTWARE LICENSE, TERMS OF USE & PERSONAL DATA PRIVACY POLICY", termsEn, StringComparison.Ordinal);
    }

    [Fact]
    public void TermsAndPrivacyDocuments_LoadComprehensiveBilingualPoliciesWithBrandSubstitutionAndGuardCompliance()
    {
        string nxVi = SetupStrings.GetTermsAndPrivacyText("Nx", "PPNSystems", SetupLanguage.Vietnamese, "Nx");
        string nxEn = SetupStrings.GetTermsAndPrivacyText("Nx", "PPNSystems", SetupLanguage.English, "Nx");
        string stoVi = SetupStrings.GetTermsAndPrivacyText("STO", "STO", SetupLanguage.Vietnamese, "Chat");
        string stoEn = SetupStrings.GetTermsAndPrivacyText("STO", "STO", SetupLanguage.English, "Chat");

        foreach (string document in new[] { nxVi, nxEn, stoVi, stoEn })
        {
            Assert.True(document.Length > 6000, $"Expected comprehensive legal document, got {document.Length} chars.");
            Assert.DoesNotContain("{{", document, StringComparison.Ordinal);
            Assert.DoesNotContain("}}", document, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"(?<!\r)\n", document);
            Assert.DoesNotMatch(
                "(?<![A-Za-z])" + "or" + "gs?(?![a-z])|" + "Or" + "gs?(?![a-z])|(?<![A-Za-z])" + "OR" + "GS?(?![A-Za-z])",
                document);
            Assert.Contains("Business Source License 1.1", document, StringComparison.Ordinal);
            Assert.Contains("2030-12-21", document, StringComparison.Ordinal);
            Assert.Contains("Apache License, Version 2.0", document, StringComparison.Ordinal);
            Assert.Contains("91/2025/QH15", document, StringComparison.Ordinal);
            Assert.Contains("356/2025", document, StringComparison.Ordinal);
            Assert.Contains("X25519", document, StringComparison.Ordinal);
            Assert.Contains("ChaCha20-Poly1305", document, StringComparison.Ordinal);
            Assert.Contains("compliance.oversee.read", document, StringComparison.Ordinal);
            Assert.Contains("FCM", document, StringComparison.Ordinal);
            Assert.Contains("APNs", document, StringComparison.Ordinal);
            Assert.Contains("WNS", document, StringComparison.Ordinal);
            Assert.Contains("Zalo", document, StringComparison.Ordinal);
            Assert.Contains("ppn.system@gmail.com", document, StringComparison.Ordinal);
        }

        Assert.Contains("PPN Systems", nxVi, StringComparison.Ordinal);
        Assert.Contains("15 phút", nxVi, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\PPNSystems\Nx", nxVi, StringComparison.Ordinal);

        Assert.Contains("PPN Systems", nxEn, StringComparison.Ordinal);
        Assert.Contains("15 minutes", nxEn, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\PPNSystems\Nx", nxEn, StringComparison.Ordinal);

        Assert.Contains("STO", stoVi, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\Programs\STO", stoVi, StringComparison.Ordinal);
        Assert.Contains(@"%ProgramFiles%\STO", stoVi, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\STO\Chat", stoVi, StringComparison.Ordinal);

        Assert.Contains("STO", stoEn, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\Programs\STO", stoEn, StringComparison.Ordinal);
        Assert.Contains(@"%ProgramFiles%\STO", stoEn, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\STO\Chat", stoEn, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListAvailableReleasesAsync_CombinesStableAndPrereleaseOptionsAndInstallsSelectedVersion()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-multiversion-" + Guid.NewGuid().ToString("N"));
        string customInstallDir = Path.Combine(root, "CustomDir");
        _ = Directory.CreateDirectory(root);

        try
        {
            byte[] zip006 = CreateZipBytes("marker.txt", "version-0.0.6");
            string sha006 = Convert.ToHexStringLower(SHA256.HashData(zip006));
            string url006 = "https://github.com/ppn-systems/nx/releases/download/v0.0.6/Nx-0.0.6-windows-x64.zip";

            byte[] zip007 = CreateZipBytes("marker.txt", "version-0.0.7");
            string sha007 = Convert.ToHexStringLower(SHA256.HashData(zip007));
            string url007 = "https://github.com/ppn-systems/nx/releases/download/v0.0.7/Nx-0.0.7-windows-x64.zip";

            string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";
            Assert.True(GitHubReleaseFallback.TryBuildReleasesApiUrl(ClientBrand.ReleaseBaseUrl, out string apiUrl));

            string suffix = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "windows-arm64.zip" : "windows-x64.zip";
            string apiJson = JsonSerializer.Serialize(new[]
            {
                new GitHubReleaseItem
                {
                    TagName = "v0.0.7",
                    Draft = false,
                    Prerelease = true,
                    HtmlUrl = "https://github.com/ppn-systems/nx/releases/tag/v0.0.7",
                    Assets =
                    [
                        new GitHubReleaseAsset
                        {
                            Name = $"{ClientBrand.AssemblyName}-0.0.7-{suffix}",
                            BrowserDownloadUrl = url007,
                            Size = zip007.Length,
                            Digest = $"sha256:{sha007}",
                        },
                    ],
                },
                new GitHubReleaseItem
                {
                    TagName = "v0.0.6",
                    Draft = false,
                    Prerelease = true,
                    HtmlUrl = "https://github.com/ppn-systems/nx/releases/tag/v0.0.6",
                    Assets =
                    [
                        new GitHubReleaseAsset
                        {
                            Name = $"{ClientBrand.AssemblyName}-0.0.6-{suffix}",
                            BrowserDownloadUrl = url006,
                            Size = zip006.Length,
                            Digest = $"sha256:{sha006}",
                        },
                    ],
                },
            });

            using MultiVersionHandler handler = new(manifestUrl, apiUrl, apiJson, url006, zip006, url007, zip007);
            using HttpClient httpClient = new(handler);
            SetupInstallerEngine engine = new(httpClient, registerOsIntegration: false);

            IReadOnlyList<AvailableReleaseOption> options = await engine
                .ListAvailableReleasesAsync(CancellationToken.None)
                .ConfigureAwait(true);

            Assert.Equal(2, options.Count);
            Assert.Equal("0.0.7", options[0].Version);
            Assert.Equal("0.0.6", options[1].Version);
            Assert.Contains("0.0.6", options[1].FormatLabel(SetupLanguage.English, isRecommended: false), StringComparison.Ordinal);

            SetupInstallPlan plan = new(
                customInstallDir,
                options[1],
                CreateDesktopShortcut: false,
                CreateStartMenuShortcut: false,
                RegisterWindowsStartup: false);
            string installed = await engine.ExecuteInstallPlanAsync(plan, launchAfter: false, progress: null, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal("0.0.6", installed);
            Assert.Equal("version-0.0.6", await File.ReadAllTextAsync(Path.Combine(customInstallDir, "marker.txt")).ConfigureAwait(true));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractArchiveSafely_RejectsZipSlipTraversal()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-zipslip-" + Guid.NewGuid().ToString("N"));
        string zipPath = Path.Combine(root, "evil.zip");
        string extractDir = Path.Combine(root, "out");
        _ = Directory.CreateDirectory(root);

        try
        {
            byte[] evilBytes = CreateZipBytes("../escaped.txt", "pwn");
            File.WriteAllBytes(zipPath, evilBytes);

            _ = Assert.Throws<InvalidDataException>(() => SetupInstallerEngine.ExtractArchiveSafely(zipPath, extractDir));
            Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void WixMsiPackageDefinition_ConfiguresPerUserMajorUpgradeAndAppUserModelId()
    {
        string repoRoot = FindRepoRoot();
        string wxsPath = Path.Combine(repoRoot, "installer", "msi", "Package.wxs");
        Assert.True(File.Exists(wxsPath), $"Missing WiX definition at {wxsPath}");

        XDocument doc = XDocument.Load(wxsPath);
        XNamespace ns = "http://wixtoolset.org/schemas/v4/wxs";

        XElement? package = doc.Root?.Element(ns + "Package");
        Assert.NotNull(package);
        Assert.Equal("perUser", package.Attribute("Scope")?.Value);
        Assert.NotNull(package.Element(ns + "MajorUpgrade"));
        Assert.Contains(doc.Descendants(ns + "Directory"), d => d.Attribute("Id")?.Value == "INSTALLFOLDER");
        Assert.Contains(
            doc.Descendants(ns + "ShortcutProperty"),
            p => p.Attribute("Key")?.Value == "System.AppUserModel.ID");
    }

    [Fact]
    public async Task InstallFromManifestAsync_FallsBackToGitHubReleasesApiWhenChannelStableReturns404()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-fallback-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, "Programs");
        _ = Directory.CreateDirectory(root);

        try
        {
            byte[] zipBytes = CreateZipBytes("marker.txt", "from-v0.0.7");
            string zipSha = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
            string zipUrl = "https://github.com/ppn-systems/nx/releases/download/v0.0.7/Nx-0.0.7-windows-x64.zip";
            string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";

            Assert.True(GitHubReleaseFallback.TryBuildReleasesApiUrl(ClientBrand.ReleaseBaseUrl, out string apiUrl));
            string archAssetName = RuntimeInformation.OSArchitecture == Architecture.Arm64
                ? $"{ClientBrand.AssemblyName}-0.0.7-windows-arm64.zip"
                : $"{ClientBrand.AssemblyName}-0.0.7-windows-x64.zip";

            string apiJson = JsonSerializer.Serialize(new[]
            {
                new GitHubReleaseItem
                {
                    TagName = "v0.0.7",
                    Draft = false,
                    Prerelease = true,
                    HtmlUrl = "https://github.com/ppn-systems/nx/releases/tag/v0.0.7",
                    Assets =
                    [
                        new GitHubReleaseAsset
                        {
                            Name = archAssetName,
                            BrowserDownloadUrl = zipUrl,
                            Size = zipBytes.Length,
                            Digest = $"sha256:{zipSha}",
                        },
                    ],
                },
            });

            using FallbackReleaseHandler handler = new(manifestUrl, apiUrl, apiJson, zipUrl, zipBytes);
            using HttpClient httpClient = new(handler);
            SetupInstallerEngine engine = new(httpClient, registerOsIntegration: false);

            SetupCommandOptions opts = new(SetupMode.Install, Silent: true, installDir, StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false);
            string installedVersion = await engine.InstallFromManifestAsync(opts, progress: null, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal("0.0.7", installedVersion);
            Assert.Equal("from-v0.0.7", await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task InstallApplyStagedAndUninstall_CleanOrphansResumeRangeAndPreserveUserData()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-setup-tests-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, "Programs");
        string userDataDir = Path.Combine(root, "UserData");
        _ = Directory.CreateDirectory(userDataDir);
        string userVaultFile = Path.Combine(userDataDir, "vault.dat");
        await File.WriteAllTextAsync(userVaultFile, "encrypted-user-data").ConfigureAwait(true);

        _ = Directory.CreateDirectory(installDir);
        await File.WriteAllTextAsync(Path.Combine(installDir, "orphan-old.dll"), "stale").ConfigureAwait(true);

        try
        {
            byte[] v1Zip = CreateZipBytes("marker.txt", new string('A', 2048));
            string v1Sha = Convert.ToHexStringLower(SHA256.HashData(v1Zip));
            string zipUrl = "https://releases.example.com/app-v1.zip";

            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = ClientBrand.Slug,
                Channel = "stable",
                Version = "1.2.3",
                Artifacts = new Dictionary<string, ReleaseArtifactEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    ["win-x64"] = new ReleaseArtifactEntry
                    {
                        Url = zipUrl,
                        Sha256 = v1Sha,
                        SizeBytes = v1Zip.Length,
                        FileName = "app-v1.zip",
                    },
                    ["win-arm64"] = new ReleaseArtifactEntry
                    {
                        Url = zipUrl,
                        Sha256 = v1Sha,
                        SizeBytes = v1Zip.Length,
                        FileName = "app-v1.zip",
                    },
                },
            };

            string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";
            string manifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);

            using ResumingReleaseHandler handler = new(manifestUrl, manifestJson, zipUrl, v1Zip);
            using HttpClient httpClient = new(handler);
            SetupInstallerEngine engine = new(httpClient, registerOsIntegration: false);

            SetupCommandOptions installOpts = new(SetupMode.Install, Silent: true, installDir, StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false);
            string installedVersion = await engine.InstallFromManifestAsync(installOpts, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("1.2.3", installedVersion);
            Assert.True(handler.UsedRangeResume);
            Assert.False(File.Exists(Path.Combine(installDir, "orphan-old.dll")));
            Assert.Equal(new string('A', 2048), await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));

            byte[] v2Zip = CreateZipBytes("marker.txt", "v2");
            string stagedZipPath = Path.Combine(root, "staged-v2.zip");
            await File.WriteAllBytesAsync(stagedZipPath, v2Zip).ConfigureAwait(true);

            SetupCommandOptions updateOpts = new(SetupMode.ApplyStaged, Silent: true, installDir, stagedZipPath, WaitPid: 0, TargetVersion: "1.2.4", LaunchAfter: false);
            await engine.ApplyStagedUpdateAsync(updateOpts, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("v2", await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));

            SetupCommandOptions uninstallOpts = new(SetupMode.Uninstall, Silent: true, installDir, StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false);
            await engine.UninstallAsync(uninstallOpts, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.False(Directory.Exists(installDir));
            Assert.True(File.Exists(userVaultFile));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static byte[] CreateZipBytes(string entryName, string content)
    {
        using MemoryStream ms = new();
        using (ZipArchive archive = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.CreateEntry(entryName);
            using Stream s = entry.Open();
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            s.Write(bytes, 0, bytes.Length);
        }

        return ms.ToArray();
    }

    private sealed class MultiVersionHandler(
        string manifestUrl,
        string apiUrl,
        string apiJson,
        string url006,
        byte[] zip006,
        string url007,
        byte[] zip007)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (string.Equals(url, manifestUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (string.Equals(url, apiUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(apiJson, Encoding.UTF8, "application/json"),
                });
            }

            if (string.Equals(url, url006, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zip006),
                });
            }

            if (string.Equals(url, url007, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zip007),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class FallbackReleaseHandler(string manifestUrl, string apiUrl, string apiJson, string zipUrl, byte[] zipBytes)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (string.Equals(url, manifestUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (string.Equals(url, apiUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(apiJson, Encoding.UTF8, "application/json"),
                });
            }

            if (string.Equals(url, zipUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class ResumingReleaseHandler(string manifestUrl, string manifestJson, string zipUrl, byte[] zipBytes)
        : HttpMessageHandler
    {
        private int _zipAttempts;

        public bool UsedRangeResume { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (string.Equals(url, manifestUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json"),
                });
            }

            if (string.Equals(url, zipUrl, StringComparison.OrdinalIgnoreCase))
            {
                int attempt = Interlocked.Increment(ref _zipAttempts);
                if (attempt == 1)
                {
                    int split = zipBytes.Length / 2;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new TruncatingStreamContent(zipBytes[..split]),
                    });
                }

                if (request.Headers.Range is { Ranges.Count: > 0 } rangeHeader)
                {
                    foreach (RangeItemHeaderValue range in rangeHeader.Ranges)
                    {
                        if (range.From is { } from && from >= 0 && from < zipBytes.Length)
                        {
                            this.UsedRangeResume = true;
                            byte[] remaining = zipBytes[(int)from..];
                            HttpResponseMessage partial = new(HttpStatusCode.PartialContent)
                            {
                                Content = new ByteArrayContent(remaining),
                            };
                            partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, zipBytes.Length - 1, zipBytes.Length);
                            return Task.FromResult(partial);
                        }
                    }
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class TruncatingStreamContent(byte[] prefix) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new IOException("Simulated mid-stream disconnect."));

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new FailingAfterPrefixStream(prefix));

        protected override bool TryComputeLength(out long length)
        {
            length = prefix.Length * 2L;
            return true;
        }
    }

    private sealed class FailingAfterPrefixStream(byte[] prefix) : Stream
    {
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => prefix.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset >= prefix.Length)
            {
                throw new IOException("Simulated mid-stream disconnect.");
            }

            int toCopy = Math.Min(count, prefix.Length - _offset);
            Array.Copy(prefix, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset >= prefix.Length)
            {
                throw new IOException("Simulated mid-stream disconnect.");
            }

            int toCopy = Math.Min(buffer.Length, prefix.Length - _offset);
            prefix.AsSpan(_offset, toCopy).CopyTo(buffer.Span);
            _offset += toCopy;
            return ValueTask.FromResult(toCopy);
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
