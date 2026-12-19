// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nx.Client.Sessions;
using Nx.Shell.Platform;
using Xunit;

namespace Nx.UI.Tests;

public sealed class FileSessionTokenVaultTests : IDisposable
{
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-vault-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "sessions.bin");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task WriteThenRead_RoundTripsEntryAndDeviceId()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry entry = Entry("acme", "token-one", 10);
        Guid deviceId = await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await vault.WriteAsync(entry).ConfigureAwait(true);

        FileSessionTokenVault reopened = new(this.FilePath);
        SessionVaultEntry? read = await reopened.ReadAsync(entry.Key).ConfigureAwait(true);

        Assert.Equal(entry, read);
        Assert.Equal(deviceId, await reopened.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Characterize_TwoAccountsAndDeviceId_SurviveReopen()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry a = Entry("a", "t1", 5);
        SessionVaultEntry b = Entry("b", "t2", 6);
        Guid deviceId = await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await vault.WriteAsync(a).ConfigureAwait(true);
        await vault.WriteAsync(b).ConfigureAwait(true);

        FileSessionTokenVault reopened = new(this.FilePath);

        Assert.Equal(a, await reopened.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(b, await reopened.ReadAsync(b.Key).ConfigureAwait(true));
        Assert.Equal(deviceId, await reopened.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Characterize_MissingFile_ReadsEmptyAndCreatesDeviceIdFile()
    {
        FileSessionTokenVault vault = new(this.FilePath);

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));
        Assert.False(File.Exists(this.FilePath));
        Assert.NotEqual(Guid.Empty, await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
        Assert.True(File.Exists(this.FilePath));
    }

    [Fact]
    public async Task DeviceId_IsCreatedOnceAndStable()
    {
        FileSessionTokenVault vault = new(this.FilePath);

        Guid first = await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        Guid second = await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await vault.WriteAsync(Entry("acme", "t", 1)).ConfigureAwait(true);
        Guid third = await new FileSessionTokenVault(this.FilePath).GetOrCreateDeviceIdAsync().ConfigureAwait(true);

        Assert.NotEqual(Guid.Empty, first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
    }

    [Fact]
    public async Task ReadMostRecent_ReturnsHighestLastUsed()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));
        await vault.WriteAsync(Entry("a", "t1", 5)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("b", "t2", 50)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("c", "t3", 20)).ConfigureAwait(true);

        SessionVaultEntry? best = await vault.ReadMostRecentAsync().ConfigureAwait(true);

        Assert.Equal("b", best!.Key.OrganizationSlug);
    }

    [Fact]
    public async Task Delete_RemovesOnlyThatEntry()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry a = Entry("a", "t1", 5);
        SessionVaultEntry b = Entry("b", "t2", 6);
        await vault.WriteAsync(a).ConfigureAwait(true);
        await vault.WriteAsync(b).ConfigureAwait(true);

        await vault.DeleteAsync(a.Key).ConfigureAwait(true);
        await vault.DeleteAsync(a.Key).ConfigureAwait(true);

        Assert.Null(await vault.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(b, await vault.ReadAsync(b.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task CorruptFile_ReadsAsEmptyVault()
    {
        _ = Directory.CreateDirectory(_dir);
        await File.WriteAllBytesAsync(this.FilePath, Encoding.UTF8.GetBytes("{ not json")).ConfigureAwait(true);
        FileSessionTokenVault vault = new(this.FilePath);

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));
        Assert.Null(await vault.ReadAsync(Entry("a", "t", 1).Key).ConfigureAwait(true));
        Assert.NotEqual(Guid.Empty, await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task UnprotectThrows_ReadsAsEmptyVault()
    {
        FileSessionTokenVault writer = new(this.FilePath);
        await writer.WriteAsync(Entry("a", "t", 1)).ConfigureAwait(true);
        FileSessionTokenVault vault = new(
            this.FilePath,
            unprotect: static _ => throw new System.Security.Cryptography.CryptographicException("different user"));

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ProtectHook_IsAppliedToTheWholeFile()
    {
        static byte[] Xor(byte[] data) => [.. data.Select(static b => (byte)(b ^ 0x5A))];
        FileSessionTokenVault vault = new(this.FilePath, Xor, Xor);
        SessionVaultEntry entry = Entry("acme", "very-secret-token-value", 1);

        await vault.WriteAsync(entry).ConfigureAwait(true);

        byte[] raw = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        Assert.DoesNotContain("very-secret-token-value", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
        Assert.DoesNotContain("acme", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
        Assert.Equal(entry, await vault.ReadAsync(entry.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task FailedWrite_LeavesNoTempFile()
    {
        // A directory at the target path makes the final move fail after the temp was written.
        _ = Directory.CreateDirectory(this.FilePath);
        FileSessionTokenVault vault = new(this.FilePath);

        _ = await Assert.ThrowsAnyAsync<Exception>(async () => await vault.WriteAsync(Entry("a", "secret-token", 1)).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(File.Exists(this.FilePath + ".tmp"));
    }

    [Fact]
    public async Task StaleTempFile_IsReplacedAndOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Directory.CreateDirectory(_dir);
        string temp = this.FilePath + ".tmp";
        await File.WriteAllTextAsync(temp, "stale").ConfigureAwait(true);
        File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await new FileSessionTokenVault(this.FilePath).WriteAsync(Entry("a", "t", 1)).ConfigureAwait(true);

        Assert.False(File.Exists(temp));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(this.FilePath));
    }

    [Fact]
    public async Task UnixFileMode_IsOwnerReadWriteOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        FileSessionTokenVault vault = new(this.FilePath);
        await vault.WriteAsync(Entry("a", "t", 1)).ConfigureAwait(true);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(this.FilePath));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dir));
    }

    private static SessionVaultEntry Entry(string slug, string token, long lastUsed)
        => new(
            SessionVaultKey.Create("a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90", slug, s_member),
            "chat.example.test:443",
            "wss://chat.example.test/ws/",
            Guid.Parse("01930000-0000-7000-8000-000000000001"),
            "Tôi",
            "me@example.test",
            token,
            lastUsed);
}
