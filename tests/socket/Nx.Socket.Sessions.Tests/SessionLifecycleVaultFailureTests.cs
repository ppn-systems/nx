// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Sessions.Abstractions;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class SessionLifecycleVaultFailureTests
{
    private static readonly TimeSpan s_monitor = ReconnectBackoff.MonitorInterval;

    [Fact]
    public async Task Resume_VaultReadThrows_IsUnreachableNotRejected()
    {
        using Rig r = new();
        await r.Vault.SeedAsync(TestData.Entry("stored")).ConfigureAwait(true);
        r.Vault.ThrowOnRead = true;

        r.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => r.Vault.ReadCalls >= 1 && r.Time.TimersCreated >= 1, "first attempt failed and retry scheduled").ConfigureAwait(true);

        Assert.Equal(0, r.EndedCount);
        Assert.NotEqual(SessionState.SignedOut, r.Lifecycle.State);
        Assert.Equal(0, r.Vault.Deletes);
        Assert.NotNull(await r.Vault.InnerReadAsync(TestData.Key()).ConfigureAwait(true));

        r.Vault.ThrowOnRead = false;
        r.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => r.AuthenticatedCount == 1, "authenticated after the vault recovered").ConfigureAwait(true);

        Assert.Equal(SessionState.Connected, r.Lifecycle.State);
        Assert.Equal(0, r.EndedCount);
        Assert.Equal(0, r.Vault.Deletes);
    }

    [Fact]
    public async Task Resume_DeviceIdThrows_IsUnreachableNotRejected()
    {
        using Rig r = new();
        await r.Vault.SeedAsync(TestData.Entry("stored")).ConfigureAwait(true);
        r.Vault.ThrowOnDeviceId = true;

        r.Lifecycle.Resume(TestData.Entry("stored"));
        await Spin.UntilAsync(() => r.Vault.DeviceIdCalls >= 1 && r.Time.TimersCreated >= 1, "first attempt failed and retry scheduled").ConfigureAwait(true);

        Assert.Equal(0, r.EndedCount);
        Assert.NotEqual(SessionState.SignedOut, r.Lifecycle.State);
        Assert.Equal(0, r.Vault.Deletes);
        Assert.NotNull(await r.Vault.InnerReadAsync(TestData.Key()).ConfigureAwait(true));

        r.Vault.ThrowOnDeviceId = false;
        r.Time.Advance(ReconnectBackoff.DelayFor(0, 0.5));
        await Spin.UntilAsync(() => r.AuthenticatedCount == 1, "authenticated after the vault recovered").ConfigureAwait(true);

        Assert.Equal(SessionState.Connected, r.Lifecycle.State);
        Assert.Equal(0, r.EndedCount);
        Assert.Equal(0, r.Vault.Deletes);
    }

    [Fact]
    public async Task SignIn_VaultWriteThrows_StillSignedIn_AndPersistsLater()
    {
        using Rig r = new();
        r.Vault.ThrowOnWrite = true;

        SessionSignInResult result = await r.Lifecycle.SignInAsync("Acme", " member@example.test ", "pw", "device").ConfigureAwait(true);
        await Spin.UntilAsync(() => r.Time.TimersCreated >= 1, "monitor timer").ConfigureAwait(true);

        Assert.Equal(SessionSignInStatus.SignedIn, result.Status);
        Assert.Equal(SessionState.Connected, r.Lifecycle.State);
        Assert.Equal(0, r.Vault.Writes);
        Assert.Null(await r.Vault.InnerReadAsync(TestData.Key()).ConfigureAwait(true));

        r.Vault.ThrowOnWrite = false;
        r.Time.Advance(s_monitor);
        await Spin.UntilAsync(() => r.Vault.Writes == 1, "entry persisted by the retry").ConfigureAwait(true);

        SessionVaultEntry? stored = await r.Vault.InnerReadAsync(TestData.Key()).ConfigureAwait(true);
        Assert.NotNull(stored);
        Assert.Equal("tok-1", stored.Token);
        Assert.Equal(0, r.EndedCount);
    }

    private sealed class Rig : IDisposable
    {
        private int _authenticated;
        private int _ended;

        public Rig()
        {
            this.Transport = new FakeSessionTransport();
            this.Vault = new ThrowingVault();
            this.Time = new TrackingTimeProvider();
            this.Lifecycle = new SessionLifecycle(this.Transport, this.Vault, TestData.Server, this.Time, () => 0.5);
            this.Lifecycle.Authenticated += _ => Interlocked.Increment(ref _authenticated);
            this.Lifecycle.Ended += _ => Interlocked.Increment(ref _ended);
        }

        public FakeSessionTransport Transport { get; }

        public ThrowingVault Vault { get; }

        public TrackingTimeProvider Time { get; }

        public SessionLifecycle Lifecycle { get; }

        public int AuthenticatedCount => Volatile.Read(ref _authenticated);

        public int EndedCount => Volatile.Read(ref _ended);

        public void Dispose() => this.Lifecycle.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private sealed class ThrowingVault : ISessionTokenVault
    {
        private readonly InMemorySessionTokenVault _inner = new();
        private int _readCalls;
        private int _deviceIdCalls;
        private int _writes;
        private int _deletes;

        public volatile bool ThrowOnRead;
        public volatile bool ThrowOnDeviceId;
        public volatile bool ThrowOnWrite;

        public int ReadCalls => Volatile.Read(ref _readCalls);

        public int DeviceIdCalls => Volatile.Read(ref _deviceIdCalls);

        public int Writes => Volatile.Read(ref _writes);

        public int Deletes => Volatile.Read(ref _deletes);

        public ValueTask SeedAsync(SessionVaultEntry entry) => _inner.WriteAsync(entry);

        public ValueTask<SessionVaultEntry?> InnerReadAsync(SessionVaultKey key) => _inner.ReadAsync(key);

        public ValueTask<SessionVaultEntry?> ReadMostRecentOfOrganizationAsync(Guid organizationId, CancellationToken ct = default)
            => _inner.ReadMostRecentOfOrganizationAsync(organizationId, ct);

        public ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _readCalls);
            return this.ThrowOnRead ? ValueTask.FromException<SessionVaultEntry?>(new IOException("vault locked")) : _inner.ReadAsync(key, ct);
        }

        public ValueTask<IReadOnlyList<SessionVaultEntry>> ReadAllAsync(CancellationToken ct = default) => _inner.ReadAllAsync(ct);

        public ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default)
        {
            if (this.ThrowOnWrite)
            {
                return ValueTask.FromException(new IOException("vault locked"));
            }

            ValueTask write = _inner.WriteAsync(entry, ct);
            _ = Interlocked.Increment(ref _writes);
            return write;
        }

        public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _deletes);
            return _inner.DeleteAsync(key, ct);
        }

        public ValueTask DeleteSessionAsync(SessionVaultKey key, Guid deviceSessionId, IReadOnlyCollection<string> tokens, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _deletes);
            return _inner.DeleteSessionAsync(key, deviceSessionId, tokens, ct);
        }

        public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _deviceIdCalls);
            return this.ThrowOnDeviceId ? ValueTask.FromException<Guid>(new IOException("vault locked")) : _inner.GetOrCreateDeviceIdAsync(ct);
        }
    }
}
