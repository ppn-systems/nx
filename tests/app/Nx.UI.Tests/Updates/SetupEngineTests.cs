// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
        Assert.False(install.Relocated);
        Assert.False(install.Confirmed);

        SetupCommandOptions staged = SetupCommandOptions.Parse(
            ["--apply-staged", "--staged-zip", "C:\\tmp\\u.zip", "--wait-pid", "4321", "--version", "2.0.0"],
            "C:\\Default");
        Assert.Equal(SetupMode.ApplyStaged, staged.Mode);
        Assert.Equal("C:\\tmp\\u.zip", staged.StagedZipPath);
        Assert.Equal(4321, staged.WaitPid);
        Assert.Equal("2.0.0", staged.TargetVersion);

        SetupCommandOptions uninstall = SetupCommandOptions.Parse(
            ["--uninstall", "--relocated", "--confirmed"],
            "C:\\Default");
        Assert.Equal(SetupMode.Uninstall, uninstall.Mode);
        Assert.False(uninstall.LaunchAfter);
        Assert.True(uninstall.Relocated);
        Assert.True(uninstall.Confirmed);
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
