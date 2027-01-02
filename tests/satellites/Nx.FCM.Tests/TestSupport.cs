// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Providers;

namespace Nx.FCM.Tests;

internal sealed record CapturedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>Fake <see cref="HttpMessageHandler"/> that records requests and returns scripted responses.</summary>
internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<CapturedRequest, HttpResponseMessage> _respond;

    public FakeHandler(Func<CapturedRequest, HttpResponseMessage> respond) => _respond = respond;

    public ConcurrentQueue<CapturedRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
        {
            headers[header.Key] = string.Join(",", header.Value);
        }

        string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        CapturedRequest captured = new(request.Method, request.RequestUri!, headers, body);
        this.Requests.Enqueue(captured);
        return _respond(captured);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class StaticTokenSource : IAccessTokenSource
{
    public int Invalidations { get; private set; }

    public ValueTask<string> GetTokenAsync(CancellationToken ct) => ValueTask.FromResult("test-bearer");

    public void Invalidate() => this.Invalidations++;
}

internal static class Samples
{
    public static readonly OrganizationId Organization = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static NotificationOutboxEntry Entry(NotificationReason reason = NotificationReason.DirectMessage, short attempts = 1) => new()
    {
        OrganizationId = Organization,
        Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        MemberId = new MemberId(Guid.Parse("33333333-3333-3333-3333-333333333333")),
        RoomId = new RoomId(Guid.Parse("44444444-4444-4444-4444-444444444444")),
        RoomSeq = 42,
        ConversationId = Guid.Parse("55555555-5555-5555-5555-555555555555"),
        Reason = reason,
        Attempts = attempts,
    };

    public static PushDeviceRecord Device(PushProvider provider, PushPlatform platform, string token, string locale = "vi-VN") => new()
    {
        OrganizationId = Organization,
        Id = Guid.NewGuid(),
        MemberId = new MemberId(Guid.Parse("33333333-3333-3333-3333-333333333333")),
        Provider = provider,
        Platform = platform,
        Token = token,
        Locale = locale,
    };

    public static string ServiceAccountBase64(string tokenUri)
    {
        using RSA rsa = RSA.Create(2048);
        string pem = rsa.ExportPkcs8PrivateKeyPem();
        string json = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, string> { ["client_email"] = "svc@example.iam.gserviceaccount.com", ["private_key"] = pem, ["token_uri"] = tokenUri },
            TestJson.Context.DictionaryStringString);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    public static string ApnsKeyBase64()
    {
        using ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(ecdsa.ExportPkcs8PrivateKeyPem()));
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class TestJson : System.Text.Json.Serialization.JsonSerializerContext
{
    public static TestJson Context => Default;
}

/// <summary>Recording in-memory <see cref="IPushDeliveryStore"/>.</summary>
internal sealed class FakePushStore : IPushDeliveryStore, IOrganizationDirectory
{
    public List<string> Calls { get; } = [];

    public List<(Guid Id, string Code)> NoDevice { get; } = [];

    public List<(Guid Id, string Code)> Failed { get; } = [];

    public List<(Guid Id, DateTimeOffset DueAt)> Retried { get; } = [];

    public List<Guid> Sent { get; } = [];

    public List<Guid> Invalidated { get; } = [];

    public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OrganizationId>>([Samples.Organization]);

    public Dictionary<Guid, Queue<IReadOnlyList<PushJob>>> ClaimScript { get; } = [];

    public List<Guid> ClaimedOrganizations { get; } = [];

    /// <summary>Pending jobs per organization; a claim takes at most its limit, as the real store does.</summary>
    public Dictionary<Guid, Queue<PushJob>> Backlog { get; } = [];

    public Func<OrganizationId, Exception?>? ClaimFault { get; set; }

    /// <summary>Returns a task that stands for a claim still running, or <see langword="null"/> to claim at once.</summary>
    public Func<OrganizationId, Task<IReadOnlyList<PushJob>>?>? ClaimHold { get; set; }

    public int ExpireResult { get; set; }

    /// <summary>Invoked after each recorded no-device mark or claim, so tests wait on a signal instead of polling.</summary>
    public Action? OnChanged { get; set; }

    public async Task<PushClaim> ClaimPushJobsAsync(OrganizationId organizationId, TimeSpan staleClaimAge, TimeSpan maxJobAge, int limit, CancellationToken ct = default)
    {
        // As the real store: a cancelled token changes nothing.
        ct.ThrowIfCancellationRequested();
        lock (this.ClaimedOrganizations)
        {
            this.Recovered.Add((staleClaimAge, maxJobAge));
        }

        IReadOnlyList<PushJob> jobs = await this.TakeAsync(organizationId, limit, ct).ConfigureAwait(false);
        return new PushClaim(new PushRecoveryResult(0, this.ExpireResult), jobs);
    }

    private Task<IReadOnlyList<PushJob>> TakeAsync(OrganizationId organizationId, int limit, CancellationToken ct)
    {
        lock (this.ClaimedOrganizations)
        {
            this.ClaimedOrganizations.Add(organizationId.Value);
            this.Calls.Add("claim");
        }

        this.Changed();

        Exception? fault = this.ClaimFault?.Invoke(organizationId);
        if (fault is not null)
        {
            return Task.FromException<IReadOnlyList<PushJob>>(fault);
        }

        Task<IReadOnlyList<PushJob>>? held = this.ClaimHold?.Invoke(organizationId);
        if (held is not null)
        {
            return held.WaitAsync(ct);
        }

        lock (this.ClaimedOrganizations)
        {
            if (this.Backlog.TryGetValue(organizationId.Value, out Queue<PushJob>? backlog))
            {
                List<PushJob> claimed = [];
                while (claimed.Count < limit && backlog.TryDequeue(out PushJob? job))
                {
                    claimed.Add(job);
                }

                return Task.FromResult<IReadOnlyList<PushJob>>(claimed);
            }

            if (this.ClaimScript.TryGetValue(organizationId.Value, out Queue<IReadOnlyList<PushJob>>? queue) && queue.Count > 0)
            {
                return Task.FromResult(queue.Dequeue());
            }
        }

        return Task.FromResult<IReadOnlyList<PushJob>>([]);
    }

    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when <paramref name="condition"/> holds, checked again after every claim and record; cancels with <paramref name="ct"/>.</summary>
    public async Task UntilAsync(Func<bool> condition, CancellationToken ct)
    {
        while (true)
        {
            // Taken before the check, so a change between the check and the wait is not lost.
            Task next = Volatile.Read(ref _changed).Task;
            if (condition())
            {
                return;
            }

            await next.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    private void Changed()
    {
        this.OnChanged?.Invoke();
        _ = Interlocked.Exchange(ref _changed, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    /// <summary>Number of <see cref="RecordPushOutcomesAsync"/> calls.</summary>
    public int RecordCalls { get; private set; }

    /// <summary>Every outcome list passed to <see cref="RecordPushOutcomesAsync"/>, one entry per call.</summary>
    public List<IReadOnlyList<PushJobOutcome>> RecordedBatches { get; } = [];

    /// <summary>Stands for a write still running; it is given the token of the write.</summary>
    public Func<CancellationToken, Task>? RecordHold { get; set; }

    public Task RecordPushOutcomesAsync(OrganizationId organizationId, IReadOnlyList<PushJobOutcome> outcomes, CancellationToken ct = default)
    {
        if (this.RecordHold is { } hold)
        {
            return hold(ct);
        }

        // As the real store: a cancelled token writes nothing.
        ct.ThrowIfCancellationRequested();
        lock (this.ClaimedOrganizations)
        {
            this.Calls.Add("record");
            this.RecordCalls++;
            this.RecordedBatches.Add(outcomes);
            foreach (PushJobOutcome outcome in outcomes)
            {
                switch (outcome.State)
                {
                    case PushDeliveryState.Sent:
                        this.Sent.Add(outcome.OutboxId);
                        break;
                    case PushDeliveryState.Pending:
                        this.Retried.Add((outcome.OutboxId, outcome.DueAt!.Value));
                        break;
                    case PushDeliveryState.Failed:
                        this.Failed.Add((outcome.OutboxId, outcome.FailureCode));
                        break;
                    case PushDeliveryState.NoDevice:
                        this.NoDevice.Add((outcome.OutboxId, outcome.FailureCode));
                        break;
                    case PushDeliveryState.Sending:
                    default:
                        break;
                }

                this.Invalidated.AddRange(outcome.InvalidatedDeviceIds);
            }
        }

        this.Changed();
        return Task.CompletedTask;
    }

    public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
        => Task.FromResult(device);

    public List<(TimeSpan StaleClaimAge, TimeSpan MaxJobAge)> Recovered { get; } = [];
}

/// <summary>Scripted <see cref="IPushSender"/>.</summary>
internal sealed class ScriptedSender : IPushSender
{
    private readonly Func<PushDeviceRecord, PushSendResult> _result;

    public ScriptedSender(PushProvider provider, Func<PushDeviceRecord, PushSendResult> result)
    {
        this.Provider = provider;
        _result = result;
    }

    public PushProvider Provider { get; }

    public int Sends { get; private set; }

    public Task<PushSendResult> SendAsync(Nx.FCM.Payload.PushMessage message, PushDeviceRecord device, CancellationToken ct)
    {
        this.Sends++;
        return Task.FromResult(_result(device));
    }
}

/// <summary>Keeps the formatted log lines.</summary>
internal sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => this.Lines.Enqueue(formatter(state, exception));
}
