// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Sessions.Abstractions;

namespace Nx.Socket.Sessions.Tests;

/// <summary>
/// A fake clock that counts created timers so tests know when a delay is registered.
/// The count is published only after the timer is registered in the fake clock, so
/// <see cref="TimersCreated"/> == n means n timers can already be fired by <c>Advance</c>.
/// </summary>
internal sealed class TrackingTimeProvider : FakeTimeProvider
{
    private int _timers;
    private long? _stoppedAt;

    /// <summary>The running clock stands still from here on, as it does while a phone sleeps; the date goes on.</summary>
    public void StopRunningClock() => _stoppedAt = base.GetTimestamp();

    public override long GetTimestamp() => _stoppedAt ?? base.GetTimestamp();

    /// <summary>Moves the date alone: no timer comes due and the running clock stays.</summary>
    public TimeSpan DateChange { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + this.DateChange;

    public int TimersCreated => Volatile.Read(ref _timers);

    /// <summary>Runs on the creating thread immediately after the count becomes visible (regression-test hook).</summary>
    internal Action? OnTimerCounted { get; set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        _ = Interlocked.Increment(ref _timers);
        this.OnTimerCounted?.Invoke();
        return timer;
    }
}

internal static class Spin
{
    public static async Task UntilAsync(Func<bool> condition, string what)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException("Timed out waiting for: " + what);
            }

            await Task.Yield();
        }
    }

    public static async Task YieldManyAsync(int times = 200)
    {
        for (int i = 0; i < times; i++)
        {
            await Task.Yield();
        }
    }
}

internal sealed class FakeSessionTransport : ISessionTransport
{
    private readonly ConcurrentQueue<object> _connects = new();
    private readonly ConcurrentQueue<object> _signIns = new();
    private readonly ConcurrentQueue<object> _auths = new();
    private readonly List<Action<SessionRevokeReason>> _revoked = [];
    private int _connectCalls;
    private int _signInCalls;
    private int _authCalls;
    private int _signOutCalls;

    public ConcurrentQueue<string> Log { get; } = new();

    public ConcurrentQueue<string> AuthTokens { get; } = new();

    public ConcurrentQueue<Guid> SignInDeviceIds { get; } = new();

    public ConcurrentQueue<Guid> AuthDeviceIds { get; } = new();

    public volatile bool IsConnectedValue;

    public bool HangSignOut { get; set; }

    /// <summary>A held <see cref="AuthenticateAsync"/> then answers even after its token was cancelled.</summary>
    public bool AuthIgnoresCancellation { get; set; }

    public bool SignOutThrows { get; set; }

    /// <summary>A sign-out that is never answered, and ends only when its token is cancelled.</summary>
    public bool SignOutWaitsForItsToken { get; set; }

    /// <summary>Whether a sign-out was asked for with a token that was already cancelled.</summary>
    public bool SignOutStartedCancelled { get; private set; }

    public int ConnectCalls => Volatile.Read(ref _connectCalls);

    public int SignInCalls => Volatile.Read(ref _signInCalls);

    public int AuthCalls => Volatile.Read(ref _authCalls);

    public int SignOutCalls => Volatile.Read(ref _signOutCalls);

    public bool IsConnected => IsConnectedValue;

    private TaskCompletionSource? _authGate;

    public void EnqueueConnect(TransportConnectStatus status) => _connects.Enqueue(status);

    public void EnqueueConnectFailure() => _connects.Enqueue(new IOException("connect"));

    public void EnqueueConnectRefusal() => _connects.Enqueue(new SessionRefusedException(OpStatus.RateLimited, new IOException("refused")));

    public void EnqueueConnectCancelled() => _connects.Enqueue(new OperationCanceledException());

    /// <summary>The next resume waits; cancelling the returned source is what a dropped connection does to it.</summary>
    public TaskCompletionSource<SessionAuthReply> EnqueuePendingAuth()
    {
        TaskCompletionSource<SessionAuthReply> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _auths.Enqueue(pending);
        return pending;
    }

    public void EnqueueSignIn(SessionAuthReply reply) => _signIns.Enqueue(reply);

    public void EnqueueSignInFailure() => _signIns.Enqueue(new IOException("signin"));

    public void EnqueueAuth(SessionAuthReply reply) => _auths.Enqueue(reply);

    public void EnqueueAuthFailure() => _auths.Enqueue(new IOException("auth"));

    public Task<TransportConnectStatus> ConnectAsync(CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _connectCalls);
        TransportConnectStatus status = TransportConnectStatus.Connected;
        if (_connects.TryDequeue(out object? next))
        {
            if (next is Exception ex)
            {
                return Task.FromException<TransportConnectStatus>(ex);
            }

            status = (TransportConnectStatus)next;
        }

        IsConnectedValue = status == TransportConnectStatus.Connected;
        return Task.FromResult(status);
    }

    private int _pingCalls;

    public int PingCalls => Volatile.Read(ref _pingCalls);

    /// <summary>What a ping does; without one it is answered.</summary>
    public Func<Task<bool>>? Ping { get; set; }

    public Task<bool> PingAsync(TimeSpan limit, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _pingCalls);
        return this.Ping?.Invoke() ?? Task.FromResult(true);
    }

    public Task<SessionAuthReply> SignInWithPasswordAsync(string organizationSlug, string email, string password, Guid deviceId, string deviceName, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _signInCalls);
        this.SignInDeviceIds.Enqueue(deviceId);
        return Next(_signIns, TestData.Reply("tok-1"));
    }

    /// <summary>Holds every <see cref="AuthenticateAsync"/> call until the returned action is invoked.</summary>
    public Action HoldAuth()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _authGate = gate;
        return () => gate.TrySetResult();
    }

    public Task<SessionAuthReply> AuthenticateAsync(string sessionToken, Guid deviceId, CancellationToken ct = default)
    {
        this.AuthTokens.Enqueue(sessionToken);
        this.AuthDeviceIds.Enqueue(deviceId);
        _ = Interlocked.Increment(ref _authCalls);
        TaskCompletionSource? gate = _authGate;
        if (gate is null)
        {
            return _auths.TryPeek(out object? head) && head is TaskCompletionSource<SessionAuthReply> && _auths.TryDequeue(out _)
                ? ((TaskCompletionSource<SessionAuthReply>)head).Task.WaitAsync(ct)
                : Next(_auths, TestData.Reply("tok-rotated"));
        }

        return this.AuthenticateGatedAsync(gate, ct);
    }

    private async Task<SessionAuthReply> AuthenticateGatedAsync(TaskCompletionSource gate, CancellationToken ct)
    {
        await gate.Task.WaitAsync(this.AuthIgnoresCancellation ? CancellationToken.None : ct).ConfigureAwait(false);
        return await Next(_auths, TestData.Reply("tok-rotated")).ConfigureAwait(false);
    }

    public Task<OpStatus> SignOutAsync(CancellationToken ct = default)
    {
        this.Log.Enqueue("signout");
        this.SignOutStartedCancelled |= ct.IsCancellationRequested;
        _ = Interlocked.Increment(ref _signOutCalls);
        if (this.SignOutWaitsForItsToken)
        {
            return Task.Delay(Timeout.InfiniteTimeSpan, ct).ContinueWith(static _ => OpStatus.Ok, ct, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        if (this.SignOutThrows)
        {
            return Task.FromException<OpStatus>(new IOException("signout"));
        }

        return this.HangSignOut
            ? new TaskCompletionSource<OpStatus>().Task
            : Task.FromResult(OpStatus.Ok);
    }

    private readonly ConcurrentQueue<object> _keyShares = new();
    private int _keyShareCalls;

    public int KeyShareCalls => Volatile.Read(ref _keyShareCalls);

    public Action? OnKeyShare { get; set; }

    public void EnqueueKeyShare(KeyShareReply reply) => _keyShares.Enqueue(reply);

    public void EnqueueKeyShareFailure() => _keyShares.Enqueue(new IOException("share"));

    public Task<KeyShareReply> GetKeyShareAsync(CancellationToken ct = default)
    {
        this.Log.Enqueue("keyshare");
        _ = Interlocked.Increment(ref _keyShareCalls);
        this.OnKeyShare?.Invoke();
        return _keyShares.TryDequeue(out object? next)
            ? next is KeyShareReply reply ? Task.FromResult(reply) : Task.FromException<KeyShareReply>((Exception)next)
            : Task.FromResult(KeyShareReply.TryAgain);
    }

    public IDisposable SubscribeRevoked(Action<SessionRevokeReason> callback)
    {
        lock (_revoked)
        {
            _revoked.Add(callback);
        }

        return new Subscription(this, callback);
    }

    public void RaiseRevoked(SessionRevokeReason reason = SessionRevokeReason.AdminRevoked)
    {
        Action<SessionRevokeReason>[] copy;
        lock (_revoked)
        {
            copy = [.. _revoked];
        }

        foreach (Action<SessionRevokeReason> callback in copy)
        {
            callback(reason);
        }
    }

    private static Task<SessionAuthReply> Next(ConcurrentQueue<object> queue, SessionAuthReply fallback)
    {
        if (queue.TryDequeue(out object? next))
        {
            return next is Exception ex
                ? Task.FromException<SessionAuthReply>(ex)
                : Task.FromResult((SessionAuthReply)next);
        }

        return Task.FromResult(fallback);
    }

    private sealed class Subscription(FakeSessionTransport owner, Action<SessionRevokeReason> callback) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._revoked)
            {
                _ = owner._revoked.Remove(callback);
            }
        }
    }
}

internal sealed class RecordingVault(FakeSessionTransport? transport = null) : ISessionTokenVault
{
    private readonly InMemorySessionTokenVault _inner = new();
    private int _writes;
    private int _deletes;

    public volatile bool FailWrites;

    /// <summary>When set, a write is counted as started and then waits.</summary>
    public TaskCompletionSource? HoldWrites { get; set; }

    public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Writes => Volatile.Read(ref _writes);

    public int Deletes => Volatile.Read(ref _deletes);

    public void ResetCounters()
    {
        _ = Interlocked.Exchange(ref _writes, 0);
        _ = Interlocked.Exchange(ref _deletes, 0);
    }

    /// <summary>Runs once, before the next read answers.</summary>
    public Func<Task>? BeforeNextRead { get; set; }

    public ValueTask<SessionVaultEntry?> ReadMostRecentOfOrganizationAsync(Guid organizationId, CancellationToken ct = default)
        => _inner.ReadMostRecentOfOrganizationAsync(organizationId, ct);

    public async ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        if (this.BeforeNextRead is { } before)
        {
            this.BeforeNextRead = null;
            await before().ConfigureAwait(false);
        }

        return await _inner.ReadAsync(key, CancellationToken.None).ConfigureAwait(false);
    }

    public ValueTask<IReadOnlyList<SessionVaultEntry>> ReadAllAsync(CancellationToken ct = default) => _inner.ReadAllAsync(ct);

    public ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default)
    {
        if (this.FailWrites)
        {
            return ValueTask.FromException(new IOException("disk full"));
        }

        _ = Interlocked.Increment(ref _writes);
        return this.HoldWrites is { } hold ? this.HeldWriteAsync(entry, hold) : _inner.WriteAsync(entry, ct);
    }

    private async ValueTask HeldWriteAsync(SessionVaultEntry entry, TaskCompletionSource hold)
    {
        _ = this.WriteStarted.TrySetResult();
        await hold.Task.ConfigureAwait(false);
        await _inner.WriteAsync(entry).ConfigureAwait(false);
    }

    public ValueTask DeleteSessionAsync(SessionVaultKey key, Guid deviceSessionId, IReadOnlyCollection<string> tokens, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _deletes);
        transport?.Log.Enqueue("delete");
        return _inner.DeleteSessionAsync(key, deviceSessionId, tokens, ct);
    }

    public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _deletes);
        transport?.Log.Enqueue("delete");
        return _inner.DeleteAsync(key, ct);
    }

    public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default) => _inner.GetOrCreateDeviceIdAsync(ct);
}

internal static class TestData
{
    public const string ServerKey = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public static readonly Guid MemberId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid OrganizationId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly SessionServer Server = new(ServerKey, "nx.example.test", "wss://nx.example.test/ws/");

    public static SessionVaultKey Key(string serverKey = ServerKey) => SessionVaultKey.Create(serverKey, "acme", MemberId);

    public static SessionVaultEntry Entry(string token, string serverKey = ServerKey, long lastUsed = 1)
        => new(Key(serverKey), "nx.example.test", "wss://nx.example.test/ws/", OrganizationId, "Test Member", "member@example.test", token, lastUsed);

    public static SessionAuthReply Reply(string token, OpStatus status = OpStatus.Ok, IdentityAuthFailure failure = IdentityAuthFailure.None)
        => new(status, failure, token, OrganizationId, MemberId, Guid.Parse("33333333-3333-3333-3333-333333333333"), "Test Member", ["chat.read"], false);
}

internal sealed class SessionLifecycleHarness : IDisposable
{
    private int _authenticated;
    private int _endedCount;

    public SessionLifecycleHarness(Func<double>? jitter = null)
    {
        this.Transport = new FakeSessionTransport();
        this.Vault = new RecordingVault(this.Transport);
        this.Time = new TrackingTimeProvider();
        this.Lifecycle = new SessionLifecycle(this.Transport, this.Vault, TestData.Server, this.Time, jitter ?? (() => 0.5));
        this.Lifecycle.StateChanged += this.States.Enqueue;
        this.Lifecycle.Authenticated += _ => Interlocked.Increment(ref _authenticated);
        this.Lifecycle.Ended += reason =>
        {
            this.EndedReasons.Enqueue(reason);
            _ = Interlocked.Increment(ref _endedCount);
        };
    }

    public FakeSessionTransport Transport { get; }

    public RecordingVault Vault { get; }

    public TrackingTimeProvider Time { get; }

    public SessionLifecycle Lifecycle { get; }

    public ConcurrentQueue<SessionState> States { get; } = new();

    public ConcurrentQueue<SessionEndReason> EndedReasons { get; } = new();

    public int AuthenticatedCount => Volatile.Read(ref _authenticated);

    public int EndedCount => Volatile.Read(ref _endedCount);

    /// <summary>Signs in and waits until the monitor delay is registered.</summary>
    public async Task SignInAsync()
    {
        SessionSignInResult result = await this.Lifecycle.SignInAsync("Acme", " member@example.test ", "pw", "device").ConfigureAwait(true);
        Assert(result.Status == SessionSignInStatus.SignedIn, "sign-in");
        await Spin.UntilAsync(() => this.Time.TimersCreated >= 1, "monitor timer").ConfigureAwait(true);
    }

    public async Task SeedAsync(string token)
    {
        await this.Vault.WriteAsync(TestData.Entry(token)).ConfigureAwait(true);
        this.Vault.ResetCounters();
    }

    public void Dispose() => this.Lifecycle.DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static void Assert(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Precondition failed: " + what);
        }
    }
}
