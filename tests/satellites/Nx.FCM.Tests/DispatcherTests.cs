// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Push;
using Nx.FCM.Delivery;
using Nx.FCM.Providers;
using Nx.FCM.Providers.Wns;
using Nx.FCM.Providers.Apns;
using Xunit;

namespace Nx.FCM.Tests;

internal sealed class PushDispatcherHarness
{
    private static readonly SemaphoreSlim s_gate = new(8, 8);

    private readonly PushDispatcher _dispatcher;
    private readonly FakePushStore _store;

    public PushDispatcherHarness(FakePushStore store, params IPushSender[] senders)
        : this(store, new FakeTimeProvider(DateTimeOffset.UnixEpoch), senders)
    {
    }

    public PushDispatcherHarness(FakePushStore store, TimeProvider time, params IPushSender[] senders)
    {
        Dictionary<PushProvider, IPushSender> map = [];
        foreach (IPushSender sender in senders)
        {
            PushProvider provider = sender switch
            {
                ScriptedSender scripted => scripted.Provider,
                ApnsSender => PushProvider.Apns,
                WnsSender => PushProvider.Wns,
                _ => PushProvider.Fcm,
            };
            map[provider] = sender;
        }

        _store = store;
        _dispatcher = new PushDispatcher(map, s_gate, time, NullLogger.Instance);
    }

    public async Task DispatchAsync(NotificationOutboxEntry entry, params PushDeviceRecord[] devices)
    {
        PushJobOutcome outcome = await _dispatcher.DispatchAsync(new PushJob { Entry = entry, Devices = devices }, new SemaphoreSlim(8, 8), CancellationToken.None, CancellationToken.None).ConfigureAwait(false);
        await _store.RecordPushOutcomesAsync(entry.OrganizationId, [outcome], CancellationToken.None).ConfigureAwait(false);
    }
}

public sealed class DispatcherTests
{
    [Fact]
    public async Task Retry_AfterFiveAttempts_MarksFailed()
    {
        ScriptedSender sender = new(PushProvider.Fcm, static _ => new PushSendResult(PushDeviceOutcome.Retry, 503, "http_503"));
        FakePushStore store = new();
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(attempts: 5), device);

        (Guid id, string code) = Assert.Single(store.Failed);
        Assert.Equal(Samples.Entry().Id, id);
        Assert.Equal("retries_exhausted", code);
        Assert.Empty(store.Retried);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 60)]
    [InlineData(3, 300)]
    [InlineData(4, 1800)]
    public async Task Retry_BeforeBudgetEnds_SchedulesBackoff(short attempts, int seconds)
    {
        ScriptedSender sender = new(PushProvider.Fcm, static _ => new PushSendResult(PushDeviceOutcome.Retry, 503, "http_503"));
        FakePushStore store = new();
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        await new PushDispatcherHarness(store, time, sender).DispatchAsync(Samples.Entry(attempts: attempts), device);

        (_, DateTimeOffset dueAt) = Assert.Single(store.Retried);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(seconds), dueAt);
        Assert.Empty(store.Failed);
    }

    [Fact]
    public async Task SenderThrowingUnexpectedException_DoesNotLoseSiblingResults()
    {
        PushDeviceRecord good = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "good");
        PushDeviceRecord bad = Samples.Device(PushProvider.Fcm, PushPlatform.Ios, "bad");
        ScriptedSender sender = new(
            PushProvider.Fcm,
            d => d.Token == "good" ? PushSendResult.Accepted(200) : throw new System.Text.Json.JsonException("boom"));
        FakePushStore store = new();

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(), good, bad);

        Assert.Equal([Samples.Entry().Id], store.Sent);
        Assert.Empty(store.Invalidated);
    }

    [Fact]
    public async Task NoProviderConfigured_MarksNoDevice_ProviderDisabled_WithoutThrowing()
    {
        FakePushStore store = new();
        PushDeviceRecord fcm = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "t1");
        PushDeviceRecord wns = Samples.Device(PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/x");

        await new PushDispatcherHarness(store).DispatchAsync(Samples.Entry(), fcm, wns);

        Assert.Equal("provider_disabled", Assert.Single(store.NoDevice).Code);
        Assert.Empty(store.Sent);
    }

    [Fact]
    public async Task MemberWithoutDevices_MarksNoDevice()
    {
        FakePushStore store = new();

        await new PushDispatcherHarness(store).DispatchAsync(Samples.Entry());

        Assert.Equal("no_device", Assert.Single(store.NoDevice).Code);
    }

    [Fact]
    public async Task OneAcceptingDevice_MarksSent_AndInvalidatesDeadSibling()
    {
        PushDeviceRecord good = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "good");
        PushDeviceRecord dead = Samples.Device(PushProvider.Fcm, PushPlatform.Ios, "dead");
        ScriptedSender sender = new(
            PushProvider.Fcm,
            d => d.Token == "good" ? PushSendResult.Accepted(200) : new PushSendResult(PushDeviceOutcome.InvalidToken, 404, "unregistered"));
        FakePushStore store = new();

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(), good, dead);

        Assert.Equal([Samples.Entry().Id], store.Sent);
        Assert.Equal([dead.Id], store.Invalidated);
    }

    [Fact]
    public async Task MixedRetryAndInvalid_SchedulesRetry_AndStillInvalidatesTheDeadDevice()
    {
        PushDeviceRecord flaky = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "flaky");
        PushDeviceRecord dead = Samples.Device(PushProvider.Fcm, PushPlatform.Ios, "dead");
        ScriptedSender sender = new(
            PushProvider.Fcm,
            d => d.Token == "flaky"
                ? new PushSendResult(PushDeviceOutcome.Retry, 503, "http_503")
                : new PushSendResult(PushDeviceOutcome.InvalidToken, 404, "unregistered"));
        FakePushStore store = new();

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(), flaky, dead);

        _ = Assert.Single(store.Retried);
        Assert.Equal([dead.Id], store.Invalidated);
    }

    [Fact]
    public async Task RetryAfterHintLongerThanBackoff_IsUsedAsDueAt()
    {
        ScriptedSender sender = new(PushProvider.Fcm, static _ => new PushSendResult(PushDeviceOutcome.Retry, 429, "http_429", TimeSpan.FromMinutes(10)));
        FakePushStore store = new();
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(attempts: 1), device);

        (_, DateTimeOffset dueAt) = Assert.Single(store.Retried);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(600), dueAt);
    }
}
