// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Shell.Push;
using Nx.Shell.Push.Abstractions;
using Nx.Socket.Abstractions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Tests.Rooms;
using Xunit;

namespace Nx.UI.Tests.Platform;

public sealed class PushRegistrationCoordinatorTests : IAsyncLifetime
{
    private readonly List<PushRegistrationCoordinator> _created = [];

    private const string Scope = "0123456789abcdef";

    private readonly FakeTokenSource _source = new();
    private readonly FakeClient _client = new();
    private readonly SignalingDeviceIdStore _ids = new();
    private readonly SignalingTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task RegistersAfterStart_AndPersistsTheDeviceId()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();

        Assert.True(await coordinator.RegisterNowAsync());

        (PushDeviceProvider provider, PushDevicePlatform platform, string token, string appId, string locale) = Assert.Single(_client.RegisteredSnapshot());
        Assert.Equal(PushDeviceProvider.Fcm, provider);
        Assert.Equal(PushDevicePlatform.Android, platform);
        Assert.Equal("fcm-1", token);
        Assert.Equal("com.nx.chat", appId);
        Assert.Equal("vi-VN", locale);
        Assert.Equal(_client.NextDeviceId, await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task Start_RegistersInBackground()
    {
        _source.Token = "fcm-bg";
        PushRegistrationCoordinator coordinator = this.Create();

        coordinator.Start();
        await _client.WaitForRegistrationsAsync(1);

        Assert.Equal("fcm-bg", Assert.Single(_client.RegisteredSnapshot()).Token);
    }

    [Fact]
    public async Task ReRegistersOnTokenChange_AndUnregistersTheRotatedDevice()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        coordinator.Start();
        await _client.WaitForRegistrationsAsync(1);
        Guid first = _client.LastDeviceId;

        Guid second = Guid.NewGuid();
        _client.NextDeviceId = second;
        _source.Raise("fcm-2");
        await _client.WaitForRegistrationsAsync(2);
        await _ids.WaitForSavesAsync(2);
        await _client.WaitForUnregistrationsAsync(1);

        Assert.Equal(["fcm-1", "fcm-2"], [.. _client.RegisteredSnapshot().Select(r => r.Token)]);
        Assert.Contains(first, _client.UnregisteredSnapshot());
        Assert.Equal(second, await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task TokenRotation_StoresNewDeviceIdOnlyAfterRotatedDeviceIsUnregistered()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        coordinator.Start();
        await _client.WaitForRegistrationsAsync(1);
        await _ids.WaitForSavesAsync(1);
        Guid first = _client.LastDeviceId;

        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ids.BlockSave = gate;
        Guid second = Guid.NewGuid();
        _client.NextDeviceId = second;
        _source.Raise("fcm-2");
        await _client.WaitForUnregistrationsAsync(1);

        Assert.Equal(first, await _ids.LoadAsync(Scope));
        Assert.Contains(first, _client.UnregisteredSnapshot());

        gate.SetResult();
        await _ids.WaitForSavesAsync(2);

        Assert.Equal(second, await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task SignOut_UnregistersAndClearsTheStoredDeviceId()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        coordinator.Start();
        await _client.WaitForRegistrationsAsync(1);
        Assert.Equal(1, _source.SubscriberCount);
        Guid deviceId = _client.LastDeviceId;

        await coordinator.SignOutAsync();

        Assert.Equal(deviceId, Assert.Single(_client.UnregisteredSnapshot()));
        Assert.Null(await _ids.LoadAsync(Scope));

        // After sign-out, token rotation no longer registers.
        // SignOutAsync unsubscribes TokenChanged synchronously, so no handler can start a registration any more.
        Assert.Equal(0, _source.SubscriberCount);
        _source.Raise("fcm-2");
        _ = Assert.Single(_client.RegisteredSnapshot());
        Assert.Equal(1, _client.Attempts);
    }

    [Fact]
    public async Task SignOut_SwallowsServerFailures()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        Assert.True(await coordinator.RegisterNowAsync());
        _client.ThrowOnUnregister = true;

        await coordinator.SignOutAsync();

        Assert.Null(await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task SignOut_ConfirmedByTheServer_KeepsThePlatformToken()
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        Assert.True(await coordinator.RegisterNowAsync());

        await coordinator.SignOutAsync();

        Assert.Equal(0, _source.Discards);
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("refuses")]
    [InlineData("never-answers")]
    [InlineData("cancelled-before")]
    public async Task SignOut_NotConfirmedByTheServer_DiscardsThePlatformToken(string server)
    {
        _source.Token = "fcm-1";
        PushRegistrationCoordinator coordinator = this.Create();
        Assert.True(await coordinator.RegisterNowAsync());
        _client.ThrowOnUnregister = server == "throws";
        _client.UnregisterStatus = server == "refuses" ? OpStatus.Unavailable : OpStatus.Ok;
        _client.HangOnUnregister = server == "never-answers";
        using CancellationTokenSource limit = new();
        if (server == "cancelled-before")
        {
            await limit.CancelAsync();
        }

        Task signOut = coordinator.SignOutAsync(limit.Token);
        if (server == "never-answers")
        {
            await _client.WaitForUnregistrationsAsync(1);
            await limit.CancelAsync();
        }

        await signOut.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, _source.Discards);
        Assert.Null(await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task SignOut_OfADeviceThatNeverRegistered_KeepsThePlatformToken()
    {
        _source.Token = null;
        PushRegistrationCoordinator coordinator = this.Create();
        Assert.False(await coordinator.RegisterNowAsync());

        await coordinator.SignOutAsync();

        Assert.Equal(0, _source.Discards);
    }

    [Fact]
    public async Task TokenArrivingAfterACancelledSignOut_IsNotRegistered()
    {
        TaskCompletionSource<string?> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _source.HeldToken = held;
        PushRegistrationCoordinator coordinator = this.Create();
        Task<bool> register = coordinator.RegisterNowAsync();

        await coordinator.SignOutAsync(new CancellationToken(canceled: true));
        held.SetResult("fcm-new");

        Assert.False(await register.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, _client.Attempts);
    }

    [Fact]
    public async Task NullToken_DoesNothing()
    {
        _source.Token = null;
        PushRegistrationCoordinator coordinator = this.Create();

        Assert.False(await coordinator.RegisterNowAsync());

        Assert.Empty(_client.RegisteredSnapshot());
        Assert.Null(await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task TransientFailures_RetryWithBackoff_WithoutThrowing()
    {
        _source.Token = "fcm-1";
        _client.FailuresBeforeSuccess = 2;
        PushRegistrationCoordinator coordinator = this.Create();

        Task<bool> register = coordinator.RegisterNowAsync();
        await this.AdvanceThroughBackoffsAsync(2).ConfigureAwait(true);

        Assert.True(await register.ConfigureAwait(true));
        Assert.Equal(3, _client.Attempts);
        _ = Assert.Single(_client.RegisteredSnapshot());
    }

    [Fact]
    public async Task PermanentRefusal_IsNotRetried()
    {
        _source.Token = "fcm-1";
        _client.StatusToReturn = OpStatus.Invalid;
        PushRegistrationCoordinator coordinator = this.Create();

        Assert.False(await coordinator.RegisterNowAsync());

        Assert.Equal(1, _client.Attempts);
        Assert.Null(await _ids.LoadAsync(Scope));
    }

    [Fact]
    public async Task ExhaustedRetries_GiveUpWithoutThrowing()
    {
        _source.Token = "fcm-1";
        _client.FailuresBeforeSuccess = int.MaxValue;
        PushRegistrationCoordinator coordinator = this.Create();

        Task<bool> register = coordinator.RegisterNowAsync();
        await this.AdvanceThroughBackoffsAsync(2).ConfigureAwait(true);

        Assert.False(await register.ConfigureAwait(true));
        Assert.Equal(3, _client.Attempts);
    }

    [Fact]
    public async Task NullPushTokenSource_NeverYieldsAToken()
    {
        NullPushTokenSource source = new();
        source.TokenChanged += static (_, _) => { };
        Assert.Null(await source.GetTokenAsync());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (PushRegistrationCoordinator coordinator in _created)
        {
            await coordinator.DisposeAsync().ConfigureAwait(false);
        }
    }

    private PushRegistrationCoordinator Create()
    {
        PushRegistrationCoordinator coordinator = new(
            _source,
            _client,
            _ids,
            Scope,
            "com.nx.chat",
            "vi-VN",
            _time,
            [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)]);
        _created.Add(coordinator);
        return coordinator;
    }

    // Releases each backoff delay as soon as the coordinator has registered its timer (signalled by the clock), never by sleeping.
    private async Task AdvanceThroughBackoffsAsync(int delays)
    {
        for (int i = 1; i <= delays; i++)
        {
            await _time.WaitForTimersAsync(i).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class FakeTokenSource : IPushTokenSource
    {
        public string? Token { get; set; }

        private int _discards;

        public int Discards => Volatile.Read(ref _discards);

        /// <summary>When set, the next token request waits for it, whatever its cancellation token says.</summary>
        public TaskCompletionSource<string?>? HeldToken { get; set; }

        public Task DiscardTokenAsync(CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _discards);
            return Task.CompletedTask;
        }

        public PushDeviceProvider Provider => PushDeviceProvider.Fcm;

        public PushDevicePlatform Platform => PushDevicePlatform.Android;

        private EventHandler<string>? _tokenChanged;
        private int _subscribers;

        public int SubscriberCount => Volatile.Read(ref _subscribers);

        public event EventHandler<string>? TokenChanged
        {
            add
            {
                _tokenChanged += value;
                _ = Interlocked.Increment(ref _subscribers);
            }
            remove
            {
                _tokenChanged -= value;
                _ = Interlocked.Decrement(ref _subscribers);
            }
        }

        public ValueTask<string?> GetTokenAsync(CancellationToken ct = default)
            => this.HeldToken is { } held ? new ValueTask<string?>(held.Task) : ValueTask.FromResult(this.Token);

        public void Raise(string token)
        {
            this.Token = token;
            _tokenChanged?.Invoke(this, token);
        }
    }

    private sealed class FakeClient : IPushDeviceSocketClient
    {
        private readonly Lock _gate = new();
        private int _attempts;
        private readonly CountSignal _registeredSignal = new();
        private readonly CountSignal _unregisteredSignal = new();

        private readonly List<(PushDeviceProvider Provider, PushDevicePlatform Platform, string Token, string AppId, string Locale)> _registered = [];
        private readonly List<Guid> _unregistered = [];

        public IReadOnlyList<(PushDeviceProvider Provider, PushDevicePlatform Platform, string Token, string AppId, string Locale)> RegisteredSnapshot()
        {
            lock (_gate)
            {
                return [.. _registered];
            }
        }

        public IReadOnlyList<Guid> UnregisteredSnapshot()
        {
            lock (_gate)
            {
                return [.. _unregistered];
            }
        }

        public Guid NextDeviceId { get; set; } = Guid.NewGuid();

        public Guid LastDeviceId { get; private set; }

        public int FailuresBeforeSuccess { get; set; }

        public OpStatus StatusToReturn { get; set; } = OpStatus.Ok;

        public bool ThrowOnUnregister { get; set; }

        public bool HangOnUnregister { get; set; }

        public OpStatus UnregisterStatus { get; set; } = OpStatus.Ok;

        public int Attempts => Volatile.Read(ref _attempts);

        public Task<(OpStatus Status, Guid DeviceId)> RegisterPushDeviceAsync(
            PushDeviceProvider provider,
            PushDevicePlatform platform,
            string token,
            string appId,
            string locale,
            CancellationToken ct = default)
        {
            int attempt = Interlocked.Increment(ref _attempts);
            if (attempt <= this.FailuresBeforeSuccess)
            {
                throw new InvalidOperationException("transient");
            }

            if (this.StatusToReturn != OpStatus.Ok)
            {
                return Task.FromResult((this.StatusToReturn, Guid.Empty));
            }

            Guid issued;
            lock (_gate)
            {
                _registered.Add((provider, platform, token, appId, locale));
                issued = this.NextDeviceId;
                this.LastDeviceId = issued;
            }

            _registeredSignal.Increment();

            return Task.FromResult((OpStatus.Ok, issued));
        }

        public Task<OpStatus> UnregisterPushDeviceAsync(Guid deviceId, CancellationToken ct = default)
        {
            if (this.ThrowOnUnregister)
            {
                throw new InvalidOperationException("offline");
            }

            lock (_gate)
            {
                _unregistered.Add(deviceId);
            }

            _unregisteredSignal.Increment();

            return this.HangOnUnregister ? new TaskCompletionSource<OpStatus>().Task : Task.FromResult(this.UnregisterStatus);
        }

        public Task WaitForRegistrationsAsync(int count) => _registeredSignal.WaitAsync(count);

        public Task WaitForUnregistrationsAsync(int count) => _unregisteredSignal.WaitAsync(count);
    }

    private sealed class SignalingDeviceIdStore : IPushDeviceIdStore
    {
        private readonly InMemoryPushDeviceIdStore _inner = new();
        private readonly CountSignal _saved = new();

        public TaskCompletionSource? BlockSave { get; set; }

        public Task<Guid?> LoadAsync(string scopeKey, CancellationToken ct = default) => _inner.LoadAsync(scopeKey, ct);

        public async Task SaveAsync(string scopeKey, Guid? deviceId, CancellationToken ct = default)
        {
            TaskCompletionSource? gate = this.BlockSave;
            if (gate is not null)
            {
                await gate.Task.ConfigureAwait(false);
            }

            await _inner.SaveAsync(scopeKey, deviceId, ct).ConfigureAwait(false);
            _saved.Increment();
        }

        public Task WaitForSavesAsync(int count) => _saved.WaitAsync(count);
    }
}
