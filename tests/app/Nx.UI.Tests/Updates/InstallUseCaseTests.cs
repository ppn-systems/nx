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
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Releases;
using Nx.Install.Infrastructure.Storage;
using Nx.Install.Infrastructure.Windows;
using Nx.Install.Presentation;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class InstallUseCaseTests
{
    [Fact]
    public void InstallCommandAndLayoutPolicy_EnforceScopeAndSafetyInvariants()
    {
        InstallCommand install = InstallCommand.Parse(
            ["--install", "--silent", "--no-launch", "--install-dir", @"C:\Apps\STO"],
            @"C:\Default");
        Assert.Equal(InstallOperation.Install, install.Operation);
        Assert.True(install.Silent);
        Assert.False(install.LaunchAfter);
        Assert.Equal(@"C:\Apps\STO", install.InstallDir);
        Assert.False(install.Confirmed);

        InstallCommand staged = InstallCommand.Parse(
            ["--apply-staged", "--staged-zip", @"C:\tmp\u.zip", "--wait-pid", "4321", "--version", "2.0.0"],
            @"C:\Default");
        Assert.Equal(InstallOperation.ApplyStaged, staged.Operation);
        Assert.Equal(@"C:\tmp\u.zip", staged.StagedZipPath);
        Assert.Equal(4321, staged.WaitPid);
        Assert.Equal("2.0.0", staged.TargetVersion);

        InstallCommand uninstall = InstallCommand.Parse(
            ["--uninstall", "--confirmed", "--machine-scope", "1"],
            @"C:\Default");
        Assert.Equal(InstallOperation.Uninstall, uninstall.Operation);
        Assert.False(uninstall.LaunchAfter);
        Assert.True(uninstall.Confirmed);
        Assert.True(uninstall.MachineScope);

        string machineDir = InstallLayoutPolicy.GetMachineInstallDirectory("Nx");
        Assert.EndsWith("Nx", machineDir, StringComparison.Ordinal);
        Assert.True(InstallLayoutPolicy.IsUnderProgramFiles(machineDir));
        Assert.True(InstallLayoutPolicy.IsUnderProgramFiles(@"C:\Program Files\STO"));
        Assert.False(InstallLayoutPolicy.IsUnderProgramFiles(InstallLayoutPolicy.GetDefaultInstallDirectory("Nx")));

        if (OperatingSystem.IsWindows())
        {
            Assert.NotEqual(
                InstallLayoutPolicy.GetStartMenuShortcutPath("Nx", allUsers: false),
                InstallLayoutPolicy.GetStartMenuShortcutPath("Nx", allUsers: true));
        }

        string userDataRoot = Path.Combine(Path.GetTempPath(), "nx-userdata-" + Guid.NewGuid().ToString("N"));
        _ = Assert.Throws<InvalidOperationException>(() =>
            InstallLayoutPolicy.EnsureSafeUninstallTarget(userDataRoot, userDataRoot));

        InstallLayoutPolicy.EnsureSafeUninstallTarget(
            Path.Combine(Path.GetTempPath(), "nx-programs-" + Guid.NewGuid().ToString("N")),
            userDataRoot);
    }

    [Fact]
    public void PresentationParsersAndStrings_ProduceDeterministicValues()
    {
        string defaultDir = InstallLayoutPolicy.GetDefaultInstallDirectory("STO");
        Assert.EndsWith(Path.Combine("Programs", "STO"), defaultDir, StringComparison.Ordinal);
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.sto", InstallLayoutPolicy.GetUninstallRegistryKeyPath("sto"));
        Assert.Equal(@"Local\PPNSystems.Install.sto", InstallLayoutPolicy.GetInstallerMutexName("sto"));
        Assert.EndsWith(".extract", InstallLayoutPolicy.GetExtractDirectory(defaultDir), StringComparison.Ordinal);
        Assert.EndsWith("STO.Chat.cmd", InstallLayoutPolicy.GetWindowsStartupFilePath("STO.Chat.cmd"), StringComparison.Ordinal);

        Assert.Equal(0x00525D25u, Win32ColorParser.ParseColorRef("#255d52", fallbackColorRef: 0));
        Assert.True(InstallStrings.IsVietnameseLanguage(0x042A));
        Assert.False(InstallStrings.IsVietnameseLanguage(0x0409));

        string formattedNotFound = InstallStrings.FormatError(new HttpRequestException("raw", inner: null, HttpStatusCode.NotFound), "Nx");
        Assert.DoesNotContain("net_http_message_", formattedNotFound, StringComparison.Ordinal);
        Assert.Contains("404", formattedNotFound, StringComparison.Ordinal);

        string formattedMissingBrand = InstallStrings.FormatError(new BrandPackageNotFoundException("missing"), "STO");
        Assert.Contains("STO", formattedMissingBrand, StringComparison.Ordinal);

        Assert.Contains("3", InstallStrings.AvailableVersionsReady(3), StringComparison.Ordinal);
        Assert.Contains(@"C:\Users\Test\Programs\Nx", InstallStrings.ScopeCurrentUser(@"C:\Users\Test\Programs\Nx"), StringComparison.Ordinal);
        Assert.Contains(@"C:\Program Files\Nx", InstallStrings.ScopeAllUsers(@"C:\Program Files\Nx"), StringComparison.Ordinal);
    }

    [Fact]
    public void ReleasePackageAndInstallCommand_FormatDisplayLabelAndRoundTripElevatedArguments()
    {
        ReleasePackage stableRec = new(
            "1.2.0",
            "stable",
            IsPrerelease: false,
            string.Empty,
            new ReleaseArtifactEntry { SizeBytes = 50L * 1024L * 1024L });
        Assert.Equal("v1.2.0 (Ổn định — Khuyên dùng) • 50.0 MB", stableRec.FormatDisplayLabel(vietnamese: true, isRecommended: true));
        Assert.Equal("v1.2.0 (Stable — Recommended) • 50.0 MB", stableRec.FormatDisplayLabel(vietnamese: false, isRecommended: true));

        ReleasePackage prerelease = new(
            "v1.3.0-beta.1",
            "prerelease",
            IsPrerelease: true,
            string.Empty,
            new ReleaseArtifactEntry { SizeBytes = 0 });
        Assert.Equal("v1.3.0-beta.1 (Bản thử nghiệm)", prerelease.FormatDisplayLabel(vietnamese: true, isRecommended: false));
        Assert.Equal("v1.3.0-beta.1 (Pre-release)", prerelease.FormatDisplayLabel(vietnamese: false, isRecommended: false));

        InstallCommand selected = new(
            InstallOperation.Install,
            Silent: false,
            InstallDir: @"C:\Program Files\Nx",
            StagedZipPath: null,
            WaitPid: 0,
            TargetVersion: "0.0.6",
            LaunchAfter: true,
            Confirmed: true,
            MachineScope: true);

        string elevatedArgs = selected.ToElevatedInstallArguments(WindowsElevationService.QuoteArgument);
        Assert.Contains("--install", elevatedArgs, StringComparison.Ordinal);
        Assert.Contains("--version \"0.0.6\"", elevatedArgs, StringComparison.Ordinal);
        Assert.Contains("--machine-scope 1", elevatedArgs, StringComparison.Ordinal);
        Assert.Contains("--confirmed", elevatedArgs, StringComparison.Ordinal);

        InstallCommand roundTripped = InstallCommand.Parse(
            ["--install", "--version", "0.0.6", "--install-dir", @"C:\Program Files\Nx", "--machine-scope", "1", "--confirmed"],
            @"C:\Fallback");
        Assert.Equal("0.0.6", roundTripped.TargetVersion);
        Assert.Equal(@"C:\Program Files\Nx", roundTripped.InstallDir);
        Assert.True(roundTripped.MachineScope);
        Assert.True(roundTripped.Confirmed);
        Assert.True(roundTripped.LaunchAfter);
    }

    [Fact]
    public async Task CachingReleaseCatalog_CachesNonEmptyResultsInvalidateAndDoesNotCacheFailures()
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
        CountingCatalog inner = new();
        CachingReleaseCatalog catalog = new(inner);

        inner.ShouldThrow = true;
        _ = await Assert.ThrowsAsync<HttpRequestException>(() =>
            catalog.ListAvailableAsync(brand, CancellationToken.None)).ConfigureAwait(true);
        Assert.Equal(1, inner.CallCount);

        inner.ShouldThrow = false;
        IReadOnlyList<ReleasePackage> first = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);
        IReadOnlyList<ReleasePackage> second = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, inner.CallCount);
        Assert.Same(first, second);

        catalog.Invalidate();
        IReadOnlyList<ReleasePackage> third = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(3, inner.CallCount);
        Assert.NotSame(first, third);
    }

    [Fact]
    public void CanonicalLegalDocuments_ExistWithCompleteBilingualClausesAndGuardCompliance()
    {
        string repoRoot = FindRepoRoot();
        string viPath = Path.Combine(repoRoot, "installer", "legal", "terms-and-privacy.vi.txt");
        string enPath = Path.Combine(repoRoot, "installer", "legal", "terms-and-privacy.en.txt");
        Assert.True(File.Exists(viPath), $"Missing Vietnamese legal policy at {viPath}");
        Assert.True(File.Exists(enPath), $"Missing English legal policy at {enPath}");

        string vi = File.ReadAllText(viPath, Encoding.UTF8);
        string en = File.ReadAllText(enPath, Encoding.UTF8);

        string[] requiredTokens =
        [
            "{{PRODUCT_NAME}}",
            "{{PUBLISHER_NAME}}",
            "{{INSTALL_BIN_PATH}}",
            "{{MACHINE_INSTALL_BIN_PATH}}",
            "{{LOCAL_DATA_PATH}}",
            "{{LICENSE_CONTACT_EMAIL}}",
        ];

        foreach (string document in new[] { vi, en })
        {
            Assert.True(document.Length > 6000, $"Expected comprehensive legal document, got {document.Length} chars.");
            foreach (string token in requiredTokens)
            {
                Assert.Contains(token, document, StringComparison.Ordinal);
            }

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
        }

        Assert.Contains("15 phút", vi, StringComparison.Ordinal);
        Assert.Contains("15 minutes", en, StringComparison.Ordinal);
    }

    [Fact]
    public void WixMsiPackageDefinition_ConfiguresPerMachineWixUiLicenseAndAppUserModelId()
    {
        string repoRoot = FindRepoRoot();
        string wxsPath = Path.Combine(repoRoot, "installer", "msi", "Package.wxs");
        Assert.True(File.Exists(wxsPath), $"Missing WiX definition at {wxsPath}");

        XDocument doc = XDocument.Load(wxsPath);
        XNamespace ns = "http://wixtoolset.org/schemas/v4/wxs";
        XNamespace uiNs = "http://wixtoolset.org/schemas/v4/wxs/ui";

        XElement? package = doc.Root?.Element(ns + "Package");
        Assert.NotNull(package);
        Assert.Equal("perMachine", package.Attribute("Scope")?.Value);
        Assert.NotNull(package.Element(ns + "MajorUpgrade"));
        Assert.Contains(doc.Descendants(ns + "StandardDirectory"), d => d.Attribute("Id")?.Value == "ProgramFiles6432Folder");
        Assert.Contains(doc.Descendants(ns + "Directory"), d => d.Attribute("Id")?.Value == "INSTALLFOLDER");
        Assert.Contains(doc.Descendants(ns + "WixVariable"), v => v.Attribute("Id")?.Value == "WixUILicenseRtf");
        Assert.Contains(
            doc.Descendants(uiNs + "WixUI"),
            u => u.Attribute("Id")?.Value == "WixUI_InstallDir" && u.Attribute("InstallDirectory")?.Value == "INSTALLFOLDER");
        Assert.Contains(doc.Descendants(ns + "CustomAction"), c => c.Attribute("Id")?.Value == "LaunchInstalledApp");
        Assert.Contains(doc.Descendants(ns + "ShortcutProperty"), p => p.Attribute("Key")?.Value == "System.AppUserModel.ID");
    }

    [Fact]
    public async Task FallbackReleaseCatalog_CombinesManifest404FallbackAndDeduplicatesVersions()
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand() with { ReleasePublicKeySpkiBase64 = string.Empty };
        byte[] zip006 = CreateZipBytes("marker.txt", "version-0.0.6");
        string sha006 = Convert.ToHexStringLower(SHA256.HashData(zip006));
        string url006 = "https://github.com/ppn-systems/nx/releases/download/v0.0.6/Nx-0.0.6-windows-x64.zip";

        byte[] zip007 = CreateZipBytes("marker.txt", "version-0.0.7");
        string sha007 = Convert.ToHexStringLower(SHA256.HashData(zip007));
        string url007 = "https://github.com/ppn-systems/nx/releases/download/v0.0.7/Nx-0.0.7-windows-x64.zip";

        string manifestUrl = $"{brand.ReleaseBaseUrl.TrimEnd('/')}/{brand.Slug}-latest.json";
        Assert.True(GitHubReleasesApiCatalog.TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out string apiUrl));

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
                        Name = $"{brand.AssemblyName}-0.0.7-{suffix}",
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
                        Name = $"{brand.AssemblyName}-0.0.6-{suffix}",
                        BrowserDownloadUrl = url006,
                        Size = zip006.Length,
                        Digest = $"sha256:{sha006}",
                    },
                ],
            },
        });

        using MultiVersionHandler handler = new(manifestUrl, apiUrl, apiJson, url006, zip006, url007, zip007);
        using HttpClient httpClient = new(handler);
        FallbackReleaseCatalog catalog = new(new ManifestReleaseCatalog(httpClient), new GitHubReleasesApiCatalog(httpClient));

        IReadOnlyList<ReleasePackage> options = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, options.Count);
        Assert.Equal("0.0.7", options[0].Version);
        Assert.Equal("0.0.6", options[1].Version);
    }

    [Fact]
    public async Task InstallFromChannelUseCase_InstallsSelectedOlderVersionWithSemVerSortingAndSingleCatalogFetch()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-select-ver-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, "Programs");

        try
        {
            BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand() with { ReleasePublicKeySpkiBase64 = string.Empty };
            byte[] zip006 = CreateZipBytes("marker.txt", "installed-0.0.6");
            string sha006 = Convert.ToHexStringLower(SHA256.HashData(zip006));
            string url006 = "https://github.com/ppn-systems/nx/releases/download/v0.0.6/Nx-0.0.6-windows-x64.zip";

            byte[] zip007 = CreateZipBytes("marker.txt", "installed-0.0.7");
            string sha007 = Convert.ToHexStringLower(SHA256.HashData(zip007));
            string url007 = "https://github.com/ppn-systems/nx/releases/download/v0.0.7/Nx-0.0.7-windows-x64.zip";

            string manifestUrl = $"{brand.ReleaseBaseUrl.TrimEnd('/')}/{brand.Slug}-latest.json";
            Assert.True(GitHubReleasesApiCatalog.TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out string apiUrl));

            string suffix = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "windows-arm64.zip" : "windows-x64.zip";
            // Deliberately return 0.0.6 before 0.0.7 from API to prove SemVer descending sort.
            string apiJson = JsonSerializer.Serialize(new[]
            {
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
                            Name = $"{brand.AssemblyName}-0.0.6-{suffix}",
                            BrowserDownloadUrl = url006,
                            Size = zip006.Length,
                            Digest = $"sha256:{sha006}",
                        },
                    ],
                },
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
                            Name = $"{brand.AssemblyName}-0.0.7-{suffix}",
                            BrowserDownloadUrl = url007,
                            Size = zip007.Length,
                            Digest = $"sha256:{sha007}",
                        },
                    ],
                },
            });

            using MultiVersionHandler handler = new(manifestUrl, apiUrl, apiJson, url006, zip006, url007, zip007);
            using HttpClient httpClient = new(handler);
            CachingReleaseCatalog catalog = new(new FallbackReleaseCatalog(new ManifestReleaseCatalog(httpClient), new GitHubReleasesApiCatalog(httpClient)));

            IReadOnlyList<ReleasePackage> available = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("0.0.7", available[0].Version);
            Assert.Equal("0.0.6", available[1].Version);
            Assert.Equal(1, handler.ApiCallCount);

            FakeProcessController processController = new();
            FakeUninstallRegistry uninstallRegistry = new();
            FileSystemDirectorySwapper swapper = new();
            PackageDeploymentService deployment = new(
                new ZipArchiveExtractor(),
                swapper,
                processController,
                uninstallRegistry,
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance);

            InstallFromChannelUseCase installUseCase = new(
                catalog,
                httpClient,
                processController,
                swapper,
                deployment);

            InstallCommand installCmd = new(
                InstallOperation.Install,
                Silent: true,
                installDir,
                StagedZipPath: null,
                WaitPid: 0,
                TargetVersion: "0.0.6",
                LaunchAfter: false);

            string installed = await installUseCase.ExecuteAsync(brand, installCmd, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("0.0.6", installed);
            Assert.Equal(1, handler.ApiCallCount);
            Assert.Equal("installed-0.0.6", await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("v1.0.0", "1.0.0")]
    [InlineData("1.0.0", "v1.0.0")]
    public async Task InstallFromChannelUseCase_TakesAVersionNamedWithOrWithoutItsV(string asked, string offered)
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-named-" + Guid.NewGuid().ToString("N"));
        try
        {
            byte[] zip = CreateZipBytes("marker.txt", "named");
            Assert.Equal(offered, await InstallNamedAsync(root, zip, offered, asked).ConfigureAwait(true));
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
    public async Task InstallFromChannelUseCase_RefusesAVersionThatIsNotOfferedAndSaysWhichOne()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-missing-" + Guid.NewGuid().ToString("N"));
        try
        {
            ReleaseVersionNotFoundException missing = await Assert.ThrowsAsync<ReleaseVersionNotFoundException>(
                () => InstallNamedAsync(root, CreateZipBytes("marker.txt", "newest"), "2.0.0", "1.0.0")).ConfigureAwait(true);

            Assert.False(Directory.Exists(root));
            Assert.Equal(InstallStrings.VersionNotAvailable("1.0.0"), InstallStrings.FormatError(missing, "Nx"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(true, "Không có phiên bản 1.0.0 để cài đặt.")]
    [InlineData(false, "Version 1.0.0 is not available.")]
    public void VersionNotAvailable_IsSaidInBothLanguages(bool vietnamese, string expected) =>
        Assert.Equal(expected, InstallStrings.VersionNotAvailable("1.0.0", vietnamese));

    private static async Task<string> InstallNamedAsync(string root, byte[] zip, string offered, string asked)
    {
        ReleasePackage package = new(offered, "stable", false, string.Empty, new ReleaseArtifactEntry
        {
            Url = "https://releases.example.com/app.zip",
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
            SizeBytes = zip.Length,
            FileName = "app.zip",
        });
        using ArtifactServer handler = new(zip);
        using HttpClient httpClient = new(handler);
        FakeProcessController processController = new();
        FileSystemDirectorySwapper swapper = new();
        InstallFromChannelUseCase useCase = new(
            new FixedCatalog(package),
            httpClient,
            processController,
            swapper,
            new PackageDeploymentService(
                new ZipArchiveExtractor(),
                swapper,
                processController,
                new FakeUninstallRegistry(),
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance));

        return await useCase.ExecuteAsync(
            BrandInstallProfile.FromCurrentBrand(),
            new InstallCommand(InstallOperation.Install, Silent: true, Path.Combine(root, "Programs"), StagedZipPath: null, WaitPid: 0, asked, LaunchAfter: false),
            progress: null,
            CancellationToken.None).ConfigureAwait(false);
    }

    [Fact]
    public async Task ReleaseCatalogsThatTimeOut_FailAsRequestsButACancelledOneStaysCancelled()
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand() with { ReleasePublicKeySpkiBase64 = string.Empty };
        using TimingOutHandler handler = new();
        using HttpClient httpClient = new(handler);
        IReleaseCatalog[] catalogs = [new ManifestReleaseCatalog(httpClient), new GitHubReleasesApiCatalog(httpClient)];
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync().ConfigureAwait(true);

        foreach (IReleaseCatalog catalog in catalogs)
        {
            _ = await Assert.ThrowsAsync<HttpRequestException>(
                () => catalog.ListAvailableAsync(brand, CancellationToken.None)).ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => catalog.ListAvailableAsync(brand, cancelled.Token)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GitHubReleasesApiCatalog_DoesNotOfferAReleaseWithoutADigest()
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand() with { ReleasePublicKeySpkiBase64 = string.Empty };
        Assert.True(GitHubReleasesApiCatalog.TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out string apiUrl));
        string suffix = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "windows-arm64.zip" : "windows-x64.zip";
        string apiJson = JsonSerializer.Serialize(new[]
        {
            new GitHubReleaseItem
            {
                TagName = "v0.0.7",
                Assets =
                [
                    new GitHubReleaseAsset
                    {
                        Name = $"{brand.AssemblyName}-0.0.7-{suffix}",
                        BrowserDownloadUrl = "https://github.com/ppn-systems/nx/releases/download/v0.0.7/a.zip",
                        Size = 10,
                    },
                ],
            },
        });

        using MultiVersionHandler handler = new(string.Empty, apiUrl, apiJson, string.Empty, [], string.Empty, []);
        using HttpClient httpClient = new(handler);

        IReadOnlyList<ReleasePackage> offered = await new GitHubReleasesApiCatalog(httpClient)
            .ListAvailableAsync(brand, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Empty(offered);
    }

    [Theory]
    [InlineData("http://releases.example.com", "", "Invalid release channel URL.")]
    [InlineData("https://releases.example.com", "a-public-key", "Manifest signature is missing.")]
    public async Task ManifestReleaseCatalog_RefusesAChannelItCannotTrust(string baseUrl, string publicKey, string reason)
    {
        BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand() with
        {
            ReleaseBaseUrl = baseUrl,
            ReleasePublicKeySpkiBase64 = publicKey,
        };
        ReleaseChannelManifest manifest = new() { SchemaVersion = 1, Brand = brand.Slug, Version = "1.0.0" };
        manifest.Artifacts["win-x64"] = new ReleaseArtifactEntry
        {
            Url = "https://releases.example.com/app.zip",
            Sha256 = new string('a', 64),
            SizeBytes = 1,
        };
        using FixedTextHandler handler = new(JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest));
        using HttpClient httpClient = new(handler);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ManifestReleaseCatalog(httpClient).ListAvailableAsync(brand, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(reason, refused.Message);
    }

    [Fact]
    public async Task InstallFromChannelUseCase_ShowsTheRetryAndTheTransfer()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-progress-" + Guid.NewGuid().ToString("N"));
        try
        {
            BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
            // Random text does not compress, so the archive is long enough to lose the connection inside it.
            byte[] zip = CreateZipBytes("marker.txt", Convert.ToHexString(RandomNumberGenerator.GetBytes(4000)));
            ReleasePackage package = new("1.0.0", "stable", false, string.Empty, new ReleaseArtifactEntry
            {
                Url = "https://releases.example.com/app.zip",
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(zip)),
                SizeBytes = zip.Length,
                FileName = "app.zip",
            });

            using ArtifactServer handler = new(zip) { FailuresLeft = 1 };
            using HttpClient httpClient = new(handler);
            FakeProcessController processController = new();
            FileSystemDirectorySwapper swapper = new();
            InstallFromChannelUseCase useCase = new(
                new FixedCatalog(package),
                httpClient,
                processController,
                swapper,
                new PackageDeploymentService(
                    new ZipArchiveExtractor(),
                    swapper,
                    processController,
                    new FakeUninstallRegistry(),
                    NoOpOsIntegration.Instance,
                    NoOpOsIntegration.Instance));
            RecordingProgress progress = new();

            _ = await useCase.ExecuteAsync(
                brand,
                new InstallCommand(InstallOperation.Install, Silent: true, Path.Combine(root, "Programs"), StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false),
                progress,
                CancellationToken.None).ConfigureAwait(true);

            Assert.Contains(progress.Reports, static r => r.StatusText == InstallStrings.RetryingDownload(2, 3));
            InstallProgress last = progress.Reports.FindLast(static r => r.DetailText.Contains("MB/s", StringComparison.Ordinal))!;
            Assert.Equal(0.80, last.Progress, 6);
            Assert.Equal(InstallStrings.Downloading(brand.DisplayName, string.Empty), last.StatusText);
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
    public void ZipArchiveExtractor_RejectsZipSlipTraversal()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-zipslip-" + Guid.NewGuid().ToString("N"));
        string zipPath = Path.Combine(root, "evil.zip");
        string extractDir = Path.Combine(root, "out");
        _ = Directory.CreateDirectory(root);

        try
        {
            byte[] evilBytes = CreateZipBytes("../escaped.txt", "pwn");
            File.WriteAllBytes(zipPath, evilBytes);

            ZipArchiveExtractor extractor = new();
            _ = Assert.Throws<InvalidDataException>(() => extractor.ExtractSafely(zipPath, extractDir));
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
    public async Task InstallApplyStagedAndUninstallUseCases_CleanOrphansResumeRangeAndPreserveUserData()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-usecases-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, "Programs");
        string userDataDir = Path.Combine(root, "UserData");
        _ = Directory.CreateDirectory(userDataDir);
        string userVaultFile = Path.Combine(userDataDir, "vault.dat");
        await File.WriteAllTextAsync(userVaultFile, "encrypted-user-data").ConfigureAwait(true);

        _ = Directory.CreateDirectory(installDir);
        await File.WriteAllTextAsync(Path.Combine(installDir, "orphan-old.dll"), "stale").ConfigureAwait(true);

        try
        {
            BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
            byte[] v1Zip = CreateZipBytes("marker.txt", new string('A', 2048));
            string v1Sha = Convert.ToHexStringLower(SHA256.HashData(v1Zip));
            string zipUrl = "https://releases.example.com/app-v1.zip";

            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = brand.Slug,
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

            string manifestUrl = $"{brand.ReleaseBaseUrl.TrimEnd('/')}/{brand.Slug}-latest.json";
            string manifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);

            using ResumingReleaseHandler handler = new(manifestUrl, manifestJson, zipUrl, v1Zip);
            using HttpClient httpClient = new(handler);

            FakeProcessController processController = new();
            FakeUninstallRegistry uninstallRegistry = new();
            FileSystemDirectorySwapper swapper = new();
            PackageDeploymentService deployment = new(
                new ZipArchiveExtractor(),
                swapper,
                processController,
                uninstallRegistry,
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance);

            InstallFromChannelUseCase installUseCase = new(
                new ManifestReleaseCatalog(httpClient),
                httpClient,
                processController,
                swapper,
                deployment);

            InstallCommand installCmd = new(InstallOperation.Install, Silent: true, installDir, StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false);
            string installedVersion = await installUseCase.ExecuteAsync(brand, installCmd, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("1.2.3", installedVersion);
            Assert.True(handler.UsedRangeResume);
            Assert.Equal(1, uninstallRegistry.RegisterCount);
            Assert.False(File.Exists(Path.Combine(installDir, "orphan-old.dll")));
            Assert.Equal(new string('A', 2048), await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));

            byte[] v2Zip = CreateZipBytes("marker.txt", "v2");
            string stagedZipPath = Path.Combine(root, "staged-v2.zip");
            await File.WriteAllBytesAsync(stagedZipPath, v2Zip).ConfigureAwait(true);

            ApplyStagedUpdateUseCase updateUseCase = new(processController, uninstallRegistry, swapper, deployment);
            InstallCommand updateCmd = new(InstallOperation.ApplyStaged, Silent: true, installDir, stagedZipPath, WaitPid: 0, TargetVersion: "1.2.4", LaunchAfter: false);
            await updateUseCase.ExecuteAsync(brand, updateCmd, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal("v2", await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));

            UninstallUseCase uninstallUseCase = new(
                processController,
                uninstallRegistry,
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance);
            InstallCommand uninstallCmd = new(InstallOperation.Uninstall, Silent: true, installDir, StagedZipPath: null, WaitPid: 0, TargetVersion: null, LaunchAfter: false);
            await uninstallUseCase.ExecuteAsync(brand, uninstallCmd, progress: null, CancellationToken.None).ConfigureAwait(true);
            Assert.False(Directory.Exists(installDir));
            Assert.Equal(1, uninstallRegistry.RemoveCount);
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

    [Fact]
    public async Task ApplyStagedUpdateUseCase_RollsBackPreviousVersionWhenUpdatedBinaryCrashesImmediately()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-rollback-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, "Programs");
        _ = Directory.CreateDirectory(installDir);

        try
        {
            BrandInstallProfile brand = BrandInstallProfile.FromCurrentBrand();
            await File.WriteAllTextAsync(Path.Combine(installDir, brand.ExecutableFileName), "v1-exe").ConfigureAwait(true);
            await File.WriteAllTextAsync(Path.Combine(installDir, "marker.txt"), "v1-stable").ConfigureAwait(true);

            byte[] v2Zip = CreateZipBytes(
                (brand.ExecutableFileName, "v2-broken-exe"),
                ("marker.txt", "v2-broken"));
            string stagedZipPath = Path.Combine(root, "staged-broken.zip");
            await File.WriteAllBytesAsync(stagedZipPath, v2Zip).ConfigureAwait(true);

            FakeProcessController processController = new() { FailVerifiedLaunch = true };
            FileSystemDirectorySwapper swapper = new();
            PackageDeploymentService deployment = new(
                new ZipArchiveExtractor(),
                swapper,
                processController,
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance,
                NoOpOsIntegration.Instance);

            ApplyStagedUpdateUseCase updateUseCase = new(processController, NoOpOsIntegration.Instance, swapper, deployment);
            InstallCommand updateCmd = new(InstallOperation.ApplyStaged, Silent: true, installDir, stagedZipPath, WaitPid: 0, TargetVersion: "2.0.0", LaunchAfter: true);

            _ = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                updateUseCase.ExecuteAsync(brand, updateCmd, progress: null, CancellationToken.None)).ConfigureAwait(true);

            Assert.Equal("v1-stable", await File.ReadAllTextAsync(Path.Combine(installDir, "marker.txt")).ConfigureAwait(true));
            Assert.Equal(1, processController.UnverifiedLaunchCount);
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
        => CreateZipBytes((entryName, content));

    private static byte[] CreateZipBytes(params (string EntryName, string Content)[] entries)
    {
        using MemoryStream ms = new();
        using (ZipArchive archive = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string entryName, string content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName);
                using Stream s = entry.Open();
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        return ms.ToArray();
    }

    private sealed class FakeProcessController : IProcessController
    {
        public bool FailVerifiedLaunch { get; set; }
        public int UnverifiedLaunchCount { get; private set; }

        public Task WaitForExitAsync(int pid, CancellationToken cancellationToken) => Task.CompletedTask;

        public void StopProcessesInDirectory(string installDir)
        {
        }

        public Task LaunchAndVerifyAsync(string executablePath, bool verifyHealthyStartup, CancellationToken cancellationToken)
        {
            if (verifyHealthyStartup && this.FailVerifiedLaunch)
            {
                throw new InvalidOperationException("Simulated crash on startup.");
            }

            if (!verifyHealthyStartup)
            {
                this.UnverifiedLaunchCount++;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeUninstallRegistry : IUninstallRegistry
    {
        public int RegisterCount { get; private set; }
        public int RemoveCount { get; private set; }

        public bool HasMachineEntry(string brandSlug) => false;

        public bool HasAnyEntry(string brandSlug) => this.RegisterCount > 0;

        public void Register(
            string brandSlug,
            string displayName,
            string storageCompany,
            string version,
            string installDir,
            string exePath,
            string installerExePath,
            string? defaultServerHost,
            bool machineScope)
            => this.RegisterCount++;

        public void Remove(string brandSlug) => this.RemoveCount++;
    }

    private sealed class CountingCatalog : IReleaseCatalog
    {
        public int CallCount { get; private set; }
        public bool ShouldThrow { get; set; }

        public Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
        {
            this.CallCount++;
            if (this.ShouldThrow)
            {
                throw new HttpRequestException("Transient network error.");
            }

            IReadOnlyList<ReleasePackage> packages =
            [
                new ReleasePackage("1.0.0", "stable", IsPrerelease: false, string.Empty, new ReleaseArtifactEntry()),
            ];
            return Task.FromResult(packages);
        }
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
        private int _apiCallCount;

        public int ApiCallCount => Volatile.Read(ref _apiCallCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (string.Equals(url, manifestUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (string.Equals(url, apiUrl, StringComparison.OrdinalIgnoreCase))
            {
                _ = Interlocked.Increment(ref _apiCallCount);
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

    private sealed class FixedTextHandler(string text) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
    }

    private sealed class FixedCatalog(ReleasePackage package) : IReleaseCatalog
    {
        public Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleasePackage>>([package]);
    }

    private sealed class RecordingProgress : IProgress<InstallProgress>
    {
        public List<InstallProgress> Reports { get; } = [];

        public void Report(InstallProgress value) => this.Reports.Add(value);
    }
}
