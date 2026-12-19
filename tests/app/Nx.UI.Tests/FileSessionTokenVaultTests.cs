// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
    public async Task TransientReadFailure_Write_DoesNotOverwriteAndKeepsOtherAccounts()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        SessionVaultEntry b = Entry("b", "t2", 6);
        SessionVaultEntry c = Entry("c", "t3", 7);
        FileSessionTokenVault writer = new(this.FilePath, Xor, Xor);
        Guid deviceId = await writer.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await writer.WriteAsync(a).ConfigureAwait(true);
        await writer.WriteAsync(b).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);

        Hook hook = new(always: true);
        FileSessionTokenVault failing = new(this.FilePath, Xor, hook.Unprotect, hook.Delay);
        SessionVaultUnavailableException ex = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.WriteAsync(c).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(ex.IsPermanent);
        Assert.Equal(3, hook.Calls);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        FileSessionTokenVault healthy = new(this.FilePath, Xor, Xor);
        Assert.Equal(a, await healthy.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(b, await healthy.ReadAsync(b.Key).ConfigureAwait(true));
        Assert.Null(await healthy.ReadAsync(c.Key).ConfigureAwait(true));
        Assert.Equal(deviceId, await healthy.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task TransientReadFailure_GetOrCreateDeviceId_ThrowsAndKeepsDeviceId()
    {
        FileSessionTokenVault writer = new(this.FilePath, Xor, Xor);
        Guid deviceId = await writer.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);

        Hook hook = new(always: true);
        FileSessionTokenVault failing = new(this.FilePath, Xor, hook.Unprotect, hook.Delay);
        SessionVaultUnavailableException ex = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.GetOrCreateDeviceIdAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(ex.IsPermanent);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.Equal(deviceId, await new FileSessionTokenVault(this.FilePath, Xor, Xor).GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task TransientReadFailure_Read_ThrowsInsteadOfReturningNull()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(a).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);

        Hook hook = new(always: true);
        FileSessionTokenVault failing = new(this.FilePath, Xor, hook.Unprotect, hook.Delay);

        Assert.False((await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.ReadAsync(a.Key).ConfigureAwait(true)).ConfigureAwait(true)).IsPermanent);
        Assert.False((await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.ReadMostRecentAsync().ConfigureAwait(true)).ConfigureAwait(true)).IsPermanent);
        Assert.Equal(6, hook.Calls);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
    }

    [Fact]
    public async Task TransientReadFailure_Delete_DoesNotOverwrite()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(a).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);

        Hook hook = new(always: true);
        FileSessionTokenVault failing = new(this.FilePath, Xor, hook.Unprotect, hook.Delay);

        Assert.False((await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.DeleteAsync(a.Key).ConfigureAwait(true)).ConfigureAwait(true)).IsPermanent);
        Assert.Equal(3, hook.Calls);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath, Xor, Xor).ReadAsync(a.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task TransientReadFailure_RetriesBeforeGivingUp()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(a).ConfigureAwait(true);

        Hook twice = new(failFirst: 2);
        FileSessionTokenVault recovering = new(this.FilePath, Xor, twice.Unprotect, twice.Delay);
        Assert.Equal(a, await recovering.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(3, twice.Calls);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(100)], twice.Delays);

        Hook always = new(always: true);
        FileSessionTokenVault failing = new(this.FilePath, Xor, always.Unprotect, always.Delay);
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.ReadAsync(a.Key).ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(3, always.Calls);
        Assert.Equal([TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(100)], always.Delays);
    }

    [Fact]
    public async Task LockedFile_ThrowsAndLeavesFile()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath).WriteAsync(a).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        Hook hook = new(always: false);
        FileSessionTokenVault vault = new(this.FilePath, retryDelay: hook.Delay);

        using (FileStream held = new(this.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(held.CanRead);
            Assert.False((await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await vault.WriteAsync(Entry("c", "t3", 7)).ConfigureAwait(true)).ConfigureAwait(true)).IsPermanent);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.Equal(a, await vault.ReadAsync(a.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task CorruptPrimary_WithValidBackup_RestoresFromBackup()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        FileSessionTokenVault vault = new(this.FilePath);
        await vault.WriteAsync(a).ConfigureAwait(true);
        await vault.WriteAsync(Entry("b", "t2", 6)).ConfigureAwait(true);
        byte[] corrupt = Encoding.UTF8.GetBytes("{ not json");
        await File.WriteAllBytesAsync(this.FilePath, corrupt).ConfigureAwait(true);

        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath).ReadAsync(a.Key).ConfigureAwait(true));

        Assert.Equal(corrupt, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
    }

    [Fact]
    public async Task CorruptPrimary_NoBackup_QuarantinesAndReadsEmpty()
    {
        _ = Directory.CreateDirectory(_dir);
        byte[] corrupt = Encoding.UTF8.GetBytes("{ not json");
        await File.WriteAllBytesAsync(this.FilePath, corrupt).ConfigureAwait(true);
        FileSessionTokenVault vault = new(this.FilePath);

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));

        string quarantined = Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(corrupt, await File.ReadAllBytesAsync(quarantined).ConfigureAwait(true));
        Assert.False(File.Exists(this.FilePath));
        Assert.NotEqual(Guid.Empty, await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
        Assert.True(File.Exists(this.FilePath));
    }

    [Fact]
    public async Task CorruptPrimary_KeepsAtMostThreeQuarantinedFiles()
    {
        _ = Directory.CreateDirectory(_dir);
        for (int round = 0; round < 4; round++)
        {
            await File.WriteAllBytesAsync(this.FilePath, Encoding.UTF8.GetBytes("{ not json " + round)).ConfigureAwait(true);
            Assert.Null(await new FileSessionTokenVault(this.FilePath).ReadMostRecentAsync().ConfigureAwait(true));
            await Task.Delay(5).ConfigureAwait(true);
        }

        string[] kept = Directory.GetFiles(_dir, "sessions.bin.corrupt-*");
        Assert.Equal(3, kept.Length);
        Assert.DoesNotContain(kept, f => File.ReadAllText(f).EndsWith(" 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Write_KeepsPreviousGenerationAsBackup()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry a = Entry("a", "t1", 5);
        await vault.WriteAsync(a).ConfigureAwait(true);
        Assert.False(File.Exists(this.FilePath + ".bak"));
        await vault.WriteAsync(Entry("b", "t2", 6)).ConfigureAwait(true);

        string backup = this.FilePath + ".bak";
        Assert.True(File.Exists(backup));
        Assert.False(File.Exists(backup + ".tmp"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(backup));
        }

        string first = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(backup).ConfigureAwait(true));
        Assert.Contains("t1", first, StringComparison.Ordinal);
        Assert.DoesNotContain("t2", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unprotect_CryptographicException_NoBackup_Quarantines()
    {
        await new FileSessionTokenVault(this.FilePath).WriteAsync(Entry("a", "t", 1)).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        FileSessionTokenVault vault = new(
            this.FilePath,
            unprotect: static _ => throw new System.Security.Cryptography.CryptographicException("different user"));

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));

        string quarantined = Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(before, await File.ReadAllBytesAsync(quarantined).ConfigureAwait(true));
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

    private static byte[] Xor(byte[] data) => [.. data.Select(static b => (byte)(b ^ 0x5A))];

    private sealed class Hook(bool always = false, int failFirst = 0)
    {
        private int _calls;

        public int Calls => this._calls;

        public List<TimeSpan> Delays { get; } = [];

        public byte[] Unprotect(byte[] data)
        {
            this._calls++;
            return always || this._calls <= failFirst ? throw new IOException("transient") : Xor(data);
        }

        public void Delay(TimeSpan delay) => this.Delays.Add(delay);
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
