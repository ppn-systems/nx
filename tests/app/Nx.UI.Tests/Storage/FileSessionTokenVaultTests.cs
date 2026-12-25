// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Protection;
using Xunit;

namespace Nx.UI.Tests.Storage;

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
    public async Task ReadAll_ReturnsEveryEntry_TheMostRecentlyUsedFirst()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        Assert.Empty(await vault.ReadAllAsync().ConfigureAwait(true));
        SessionVaultEntry middle = Entry("a", "t1", 20);
        SessionVaultEntry oldest = Entry("b", "t2", 10);
        SessionVaultEntry newest = Entry("c", "t3", 30);
        await vault.WriteAsync(middle).ConfigureAwait(true);
        await vault.WriteAsync(oldest).ConfigureAwait(true);
        await vault.WriteAsync(newest).ConfigureAwait(true);

        Assert.Equal([newest, middle, oldest], await new FileSessionTokenVault(this.FilePath).ReadAllAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadAll_OfAFileThatCannotBeRead_Throws_AndLeavesIt()
    {
        await new FileSessionTokenVault(this.FilePath).WriteAsync(Entry("a", "t1", 1)).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        FileSessionTokenVault failing = new(
            this.FilePath,
            unprotect: static _ => throw new IOException("locked"),
            retryDelay: static _ => { });

        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await failing.ReadAllAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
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
    public async Task ReadMostRecentOfOrganization_ReturnsItsNewestEntryOnly()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        Guid organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
        Assert.Null(await vault.ReadMostRecentOfOrganizationAsync(organization).ConfigureAwait(true));
        await vault.WriteAsync(Entry("a", "t1", 10)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("b", "t2", 30)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("c", "t3", 20)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("d", "t4", 40) with { OrganizationId = Guid.CreateVersion7() }).ConfigureAwait(true);

        SessionVaultEntry? best = await new FileSessionTokenVault(this.FilePath).ReadMostRecentOfOrganizationAsync(organization).ConfigureAwait(true);

        Assert.Equal("b", best!.Key.OrganizationSlug);
        Assert.Null(await vault.ReadMostRecentOfOrganizationAsync(Guid.CreateVersion7()).ConfigureAwait(true));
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
        FakeTimeProvider time = new();
        for (int round = 0; round < 4; round++)
        {
            await File.WriteAllBytesAsync(this.FilePath, Encoding.UTF8.GetBytes("{ not json " + round)).ConfigureAwait(true);
            Assert.Null(await new FileSessionTokenVault(this.FilePath, timeProvider: time).ReadMostRecentAsync().ConfigureAwait(true));
            time.Advance(TimeSpan.FromMilliseconds(5));
        }

        string[] kept = Directory.GetFiles(_dir, "sessions.bin.corrupt-*");
        Assert.Equal(3, kept.Length);
        Assert.DoesNotContain(kept, f => File.ReadAllText(f).EndsWith(" 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CorruptPrimary_NamesQuarantineFileFromInjectedClock()
    {
        _ = Directory.CreateDirectory(_dir);
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        await File.WriteAllBytesAsync(this.FilePath, Encoding.UTF8.GetBytes("{ not json")).ConfigureAwait(true);

        Assert.Null(await new FileSessionTokenVault(this.FilePath, timeProvider: time).ReadMostRecentAsync().ConfigureAwait(true));

        string quarantined = Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(this.FilePath + ".corrupt-" + time.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), quarantined);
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
            unprotect: static _ => throw new System.Security.Cryptography.CryptographicException("different user"),
            retryDelay: static _ => { });

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));

        string quarantined = Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(before, await File.ReadAllBytesAsync(quarantined).ConfigureAwait(true));
    }

    private static readonly TimeSpan s_decryptDelay1 = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_decryptDelay2 = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task Unprotect_ArgumentException_NoBackup_QuarantinesWithoutRetry()
    {
        (byte[] before, ScriptedHook hook) = await this.WriteSingleAsync(static _ => new ArgumentException("bad")).ConfigureAwait(true);

        Assert.Null(await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadMostRecentAsync().ConfigureAwait(true));

        Assert.Equal(before, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"))).ConfigureAwait(true));
        Assert.Equal(1, hook.Calls);
        Assert.Empty(hook.Delays);
    }

    [Fact]
    public async Task Unprotect_NotSupportedException_NoBackup_QuarantinesWithoutRetry()
    {
        (byte[] before, ScriptedHook hook) = await this.WriteSingleAsync(static _ => new NotSupportedException("bad")).ConfigureAwait(true);

        Assert.Null(await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadMostRecentAsync().ConfigureAwait(true));

        Assert.Equal(before, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"))).ConfigureAwait(true));
        Assert.Equal(1, hook.Calls);
        Assert.Empty(hook.Delays);
    }

    [Fact]
    public async Task Unprotect_CryptographicException_WithValidBackup_RestoresFromBackup()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        FileSessionTokenVault writer = new(this.FilePath, Xor, Xor);
        await writer.WriteAsync(a).ConfigureAwait(true);
        await writer.WriteAsync(Entry("b", "t2", 6)).ConfigureAwait(true);
        byte[] primary = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        ScriptedHook hook = new(this.FilePath, primary, static _ => new CryptographicException("transient"));

        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadAsync(a.Key).ConfigureAwait(true));

        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(primary, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
    }

    [Fact]
    public async Task Json_NotJson_NoRetry()
    {
        _ = Directory.CreateDirectory(_dir);
        await File.WriteAllBytesAsync(this.FilePath, Encoding.UTF8.GetBytes("{ not json")).ConfigureAwait(true);
        ScriptedHook hook = new(this.FilePath, null, static _ => null);

        Assert.Null(await new FileSessionTokenVault(this.FilePath, unprotect: static d => d, retryDelay: hook.Delay).ReadMostRecentAsync().ConfigureAwait(true));

        Assert.Empty(hook.Delays);
    }

    [Fact]
    public async Task Unprotect_TransientCryptographicException_RetriesThenReads()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(a).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        ScriptedHook hook = new(this.FilePath, before, static n => n <= 2 ? new CryptographicException("transient") : null);

        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadAsync(a.Key).ConfigureAwait(true));

        Assert.Equal(3, hook.Calls);
        Assert.Equal([s_decryptDelay1, s_decryptDelay2], hook.Delays);
        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.True(hook.FileUntouched);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
    }

    [Fact]
    public async Task Unprotect_TransientCryptographicException_Write_KeepsOtherAccounts()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        SessionVaultEntry b = Entry("b", "t2", 6);
        SessionVaultEntry c = Entry("c", "t3", 7);
        FileSessionTokenVault writer = new(this.FilePath, Xor, Xor);
        Guid deviceId = await writer.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await writer.WriteAsync(a).ConfigureAwait(true);
        await writer.WriteAsync(b).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        ScriptedHook hook = new(this.FilePath, before, static n => n <= 1 ? new CryptographicException("transient") : null);

        await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).WriteAsync(c).ConfigureAwait(true);

        FileSessionTokenVault healthy = new(this.FilePath, Xor, Xor);
        Assert.Equal(a, await healthy.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(b, await healthy.ReadAsync(b.Key).ConfigureAwait(true));
        Assert.Equal(c, await healthy.ReadAsync(c.Key).ConfigureAwait(true));
        Assert.Equal(deviceId, await healthy.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
    }

    [Fact]
    public async Task Unprotect_PersistentCryptographicException_NoBackup_QuarantinesAfterBoundedRetries()
    {
        (byte[] before, ScriptedHook hook) = await this.WriteSingleAsync(static _ => new CryptographicException("persistent")).ConfigureAwait(true);
        FileSessionTokenVault vault = new(this.FilePath, Xor, hook.Unprotect, hook.Delay);

        Assert.Null(await vault.ReadMostRecentAsync().ConfigureAwait(true));

        Assert.Equal(3, hook.Calls);
        Assert.Equal([s_decryptDelay1, s_decryptDelay2], hook.Delays);
        Assert.Equal(before, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"))).ConfigureAwait(true));
        Assert.False(File.Exists(this.FilePath));
        FileSessionTokenVault fresh = new(this.FilePath, Xor, Xor);
        Assert.Null(await fresh.ReadMostRecentAsync().ConfigureAwait(true));
        Assert.NotEqual(Guid.Empty, await fresh.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Unprotect_PersistentCryptographicException_WithBackup_RetriesPrimaryOnlyThenFallsBack()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        FileSessionTokenVault writer = new(this.FilePath, Xor, Xor);
        await writer.WriteAsync(a).ConfigureAwait(true);
        await writer.WriteAsync(Entry("b", "t2", 6)).ConfigureAwait(true);
        byte[] primary = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        ScriptedHook hook = new(this.FilePath, primary, static _ => new CryptographicException("persistent"));

        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadAsync(a.Key).ConfigureAwait(true));

        Assert.Equal(3, hook.Calls);
        Assert.Equal(1, hook.OtherCalls);
        Assert.Equal([s_decryptDelay1, s_decryptDelay2], hook.Delays);
        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
        Assert.Equal(primary, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
    }

    [Fact]
    public async Task Unprotect_CryptographicThenIoFailures_UseIndependentBudgets()
    {
        SessionVaultEntry a = Entry("a", "t1", 5);
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(a).ConfigureAwait(true);
        ScriptedHook hook = new(
            this.FilePath,
            null,
            static n => n switch
            {
                1 => new IOException("transient"),
                2 => new CryptographicException("transient"),
                _ => null,
            });

        Assert.Equal(a, await new FileSessionTokenVault(this.FilePath, Xor, hook.Unprotect, hook.Delay).ReadAsync(a.Key).ConfigureAwait(true));

        Assert.Equal(3, hook.Calls);
        Assert.Equal([TimeSpan.FromMilliseconds(25), s_decryptDelay1], hook.Delays);
        Assert.Empty(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"));
    }

    // Writes one entry (Xor-protected) and returns the file bytes plus a hook that fails every call with the exception.
    private async Task<(byte[] Before, ScriptedHook Hook)> WriteSingleAsync(Func<int, Exception?> fail)
    {
        await new FileSessionTokenVault(this.FilePath, Xor, Xor).WriteAsync(Entry("a", "t1", 5)).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        return (before, new ScriptedHook(this.FilePath, before, fail));
    }

    // Unprotect hook: `decide(n)` returns the exception for the n-th call on `matches` bytes (null = succeed); other bytes always succeed.
    private sealed class ScriptedHook(string filePath, byte[]? matches, Func<int, Exception?> decide)
    {
        private readonly byte[]? _original = matches is null ? null : [.. matches];

        public int Calls { get; private set; }

        public int OtherCalls { get; private set; }

        public bool FileUntouched { get; private set; } = true;

        public List<TimeSpan> Delays { get; } = [];

        public byte[] Unprotect(byte[] data)
        {
            if (this._original is not null && !data.AsSpan().SequenceEqual(this._original))
            {
                this.OtherCalls++;
                return Xor(data);
            }

            this.Calls++;
            if (this._original is not null && !File.ReadAllBytes(filePath).AsSpan().SequenceEqual(this._original))
            {
                this.FileUntouched = false;
            }

            Exception? failure = decide(this.Calls);
            return failure is null ? Xor(data) : throw failure;
        }

        public void Delay(TimeSpan delay) => this.Delays.Add(delay);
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

    private FileSessionTokenVault Upgrading(FakeProtector fake)
        => new(
            this.FilePath,
            protect: plain => fake.Protect(plain, SecretPurpose.SessionVault),
            unprotect: stored => fake.Unprotect(stored, SecretPurpose.SessionVault, out _),
            retryDelay: static _ => { },
            isCurrentFormat: stored => fake.IsCurrent(stored, SecretPurpose.SessionVault));

    private static void AssertEnvelope(byte[] bytes, SecretScheme scheme)
    {
        Assert.True(bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x89, (byte)'N', (byte)'X', (byte)'S' }));
        Assert.Equal((byte)scheme, bytes[5]);
    }

    [Fact]
    public async Task LegacyPlaintextVault_ReadsToken_ThenUpgradesToEnvelope_SameToken_NoReLogin()
    {
        FileSessionTokenVault legacy = new(this.FilePath);
        SessionVaultEntry entry = Entry("acme", "legacy-token-value", 10);
        Guid deviceId = await legacy.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await legacy.WriteAsync(entry).ConfigureAwait(true);
        Assert.Equal((byte)'{', (await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true))[0]);
        FakeProtector fake = new();

        SessionVaultEntry? first = await this.Upgrading(fake).ReadMostRecentAsync().ConfigureAwait(true);

        Assert.NotNull(first);
        Assert.Equal(entry.Token, first.Token);
        AssertEnvelope(await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true), fake.Scheme);
        SessionVaultEntry? second = await this.Upgrading(new FakeProtector()).ReadMostRecentAsync().ConfigureAwait(true);
        Assert.Equal(entry.Token, second?.Token);
        Assert.Equal(deviceId, await this.Upgrading(new FakeProtector()).GetOrCreateDeviceIdAsync().ConfigureAwait(true));
        Assert.False(File.Exists(this.FilePath + ".bak"));
        Assert.False(File.Exists(this.FilePath + ".tmp"));
    }

    [Fact]
    public async Task Upgrade_VerifyFails_LeavesLegacyFileUntouched()
    {
        FileSessionTokenVault legacy = new(this.FilePath);
        SessionVaultEntry entry = Entry("acme", "legacy-token-value", 10);
        await legacy.WriteAsync(entry).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        FakeProtector fake = new() { CorruptOnProtect = true };

        SessionVaultEntry? read = await this.Upgrading(fake).ReadMostRecentAsync().ConfigureAwait(true);

        Assert.Equal(entry.Token, read?.Token);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.False(File.Exists(this.FilePath + ".tmp"));
        Assert.False(File.Exists(this.FilePath + ".bak"));
    }

    [Fact]
    public async Task Upgrade_DeletesLegacyBak_KeepsEnvelopeBak()
    {
        // Legacy primary: the previous generation kept by the upgrade is plaintext and must not survive.
        await new FileSessionTokenVault(this.FilePath).WriteAsync(Entry("acme", "legacy-token-value", 10)).ConfigureAwait(true);
        _ = await this.Upgrading(new FakeProtector()).ReadMostRecentAsync().ConfigureAwait(true);
        Assert.False(File.Exists(this.FilePath + ".bak"));

        // A primary in a weaker envelope: the previous generation is itself an envelope and is kept.
        File.Delete(this.FilePath);
        FakeProtector weak = new(SecretScheme.AndroidKeystore);
        FakeProtector strong = new(SecretScheme.AesGcmWrapKey);
        await this.Upgrading(weak).WriteAsync(Entry("acme", "weak-token-value", 10)).ConfigureAwait(true);

        SessionVaultEntry? read = await this.Upgrading(strong).ReadMostRecentAsync().ConfigureAwait(true);

        Assert.Equal("weak-token-value", read?.Token);
        AssertEnvelope(await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true), SecretScheme.AesGcmWrapKey);
        Assert.True(File.Exists(this.FilePath + ".bak"));
        AssertEnvelope(await File.ReadAllBytesAsync(this.FilePath + ".bak").ConfigureAwait(true), SecretScheme.AndroidKeystore);
    }

    [Fact]
    public async Task UnavailableStore_ThrowsTransient_DoesNotUpgradeOrReplace()
    {
        FakeProtector fake = new();
        await this.Upgrading(fake).WriteAsync(Entry("acme", "token-one", 10)).ConfigureAwait(true);
        byte[] before = await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true);
        fake.Unavailable = true;
        FileSessionTokenVault vault = this.Upgrading(fake);

        SessionVaultUnavailableException ex = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await vault.ReadMostRecentAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(ex.IsPermanent);
        Assert.Equal(before, await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true));
        Assert.Equal([this.FilePath], Directory.GetFiles(this._dir));
    }

    [Fact]
    public async Task UpgradeThenSignOut_DeleteEntry_DoesNotRemoveDeviceIdOrWrapKey()
    {
        FileSessionTokenVault legacy = new(this.FilePath);
        SessionVaultEntry a = Entry("a", "t1", 5);
        SessionVaultEntry b = Entry("b", "t2", 6);
        Guid deviceId = await legacy.GetOrCreateDeviceIdAsync().ConfigureAwait(true);
        await legacy.WriteAsync(a).ConfigureAwait(true);
        await legacy.WriteAsync(b).ConfigureAwait(true);

        FakeWrapKeyStore store = new();
        WrapKeySecretProtector writer = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        EnvelopeSecretProtector protector = new EnvelopeSecretProtector(writer, legacyDpapi: null).WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.OsStoreSource, writer);
        FileSessionTokenVault vault = new(
            this.FilePath,
            protect: plain => protector.Protect(plain, SecretPurpose.SessionVault),
            unprotect: stored => protector.Unprotect(stored, SecretPurpose.SessionVault, out _),
            retryDelay: static _ => { },
            isCurrentFormat: stored =>
            {
                _ = protector.Unprotect(stored, SecretPurpose.SessionVault, out bool needsUpgrade);
                return !needsUpgrade;
            });
        _ = await vault.ReadMostRecentAsync().ConfigureAwait(true);
        AssertEnvelope(await File.ReadAllBytesAsync(this.FilePath).ConfigureAwait(true), SecretScheme.AesGcmWrapKey);
        Assert.True(store.HasKey);

        await vault.DeleteAsync(a.Key).ConfigureAwait(true);

        Assert.True(File.Exists(this.FilePath));
        Assert.True(store.HasKey);
        Assert.Equal(1, store.CreateCount);
        Assert.Null(await vault.ReadAsync(a.Key).ConfigureAwait(true));
        Assert.Equal(b, await vault.ReadAsync(b.Key).ConfigureAwait(true));
        Assert.Equal(deviceId, await vault.GetOrCreateDeviceIdAsync().ConfigureAwait(true));
        Assert.Equal(b.Token, (await new FileSessionTokenVault(
            this.FilePath,
            unprotect: stored => protector.Unprotect(stored, SecretPurpose.SessionVault, out _)).ReadMostRecentAsync().ConfigureAwait(true))?.Token);
    }

    [Fact]
    public async Task DeleteTokens_RemovesOnlyAnEntryHoldingOneOfThem()
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry newer = Entry("a", "newer", 5);
        await vault.WriteAsync(newer).ConfigureAwait(true);

        await vault.DeleteSessionAsync(newer.Key, Guid.Empty, ["older"]).ConfigureAwait(true);
        Assert.Equal(newer, await vault.ReadAsync(newer.Key).ConfigureAwait(true));

        await vault.DeleteSessionAsync(newer.Key, Guid.Empty, ["older", "newer"]).ConfigureAwait(true);
        Assert.Null(await vault.ReadAsync(newer.Key).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteTokens_LeavesNoPreviousGenerationThatWouldSignTheAccountInAgain(bool replacedByNewerSignIn)
    {
        FileSessionTokenVault vault = new(this.FilePath);
        SessionVaultEntry mine = Entry("a", "mine", 5);
        SessionVaultEntry other = Entry("b", "other", 6);
        await vault.WriteAsync(mine).ConfigureAwait(true);
        await vault.WriteAsync(other).ConfigureAwait(true);
        if (replacedByNewerSignIn)
        {
            await vault.WriteAsync(mine with { Token = "newer" }).ConfigureAwait(true);
        }

        await vault.DeleteSessionAsync(mine.Key, Guid.Empty, ["mine"]).ConfigureAwait(true);
        await File.WriteAllBytesAsync(this.FilePath, [0x7B]).ConfigureAwait(true);

        FileSessionTokenVault recovered = new(this.FilePath);
        Assert.NotEqual("mine", (await recovered.ReadAsync(mine.Key).ConfigureAwait(true))?.Token);
        Assert.Equal(other, await recovered.ReadAsync(other.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteSession_MatchesTheStoredSessionIdAcrossReopen()
    {
        Guid session = Guid.NewGuid();
        SessionVaultEntry entry = Entry("a", "rotated", 5) with { DeviceSessionId = session };
        await new FileSessionTokenVault(this.FilePath).WriteAsync(entry).ConfigureAwait(true);

        FileSessionTokenVault vault = new(this.FilePath);
        await vault.DeleteSessionAsync(entry.Key, Guid.NewGuid(), []).ConfigureAwait(true);
        Assert.Equal(entry, await vault.ReadAsync(entry.Key).ConfigureAwait(true));

        await vault.DeleteSessionAsync(entry.Key, session, []).ConfigureAwait(true);
        Assert.Null(await vault.ReadAsync(entry.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteSession_InterruptedAtTheSave_HasAlreadyDroppedThePreviousGeneration()
    {
        SessionVaultEntry mine = Entry("a", "mine", 5);
        FileSessionTokenVault writer = new(this.FilePath);
        await writer.WriteAsync(mine).ConfigureAwait(true);
        await writer.WriteAsync(Entry("b", "other", 6)).ConfigureAwait(true);
        Assert.True(File.Exists(this.FilePath + ".bak"));
        FileSessionTokenVault interrupted = new(this.FilePath, protect: static _ => throw new IOException("killed"));

        _ = await Assert.ThrowsAsync<IOException>(async () => await interrupted.DeleteSessionAsync(mine.Key, Guid.Empty, ["mine"]).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(File.Exists(this.FilePath + ".bak"));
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
