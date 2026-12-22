// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Host.DataSubjects;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Tick behaviour, loop timing and log privacy of <see cref="DataSubjectWorker"/> (no database).</summary>
public sealed class DataSubjectWorkerTests
{
    private const string CanaryName = "PiiCanary Nguyen";
    private const string CanaryEmail = "canary@example.test";

    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private readonly RecordingTimeProvider _time = new(s_now);
    private readonly InMemoryDataSubjectStore _store = new();
    private readonly InMemoryStoredObjectWriter _writer = new();
    private readonly CapturingLogger _logger = new();
    private readonly IStorageObjectStore _organizations = Substitute.For<IStorageObjectStore>();

    [Fact]
    public async Task Tick_ClaimsOneRequestPerOrganization()
    {
        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        this.SetOrganizations(organizationA, organizationB);
        _ = await this.QueueExportAsync(organizationA).ConfigureAwait(true);
        _ = await this.QueueExportAsync(organizationA).ConfigureAwait(true);
        _ = await this.QueueExportAsync(organizationB).ConfigureAwait(true);

        await this.Worker(this.Runner(_writer)).TickAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, this.Count(organizationA, DataSubjectRequestStatus.Completed));
        Assert.Equal(1, this.Count(organizationA, DataSubjectRequestStatus.Queued));
        Assert.Equal(1, this.Count(organizationB, DataSubjectRequestStatus.Completed));
    }

    [Fact]
    public async Task ExpiredLease_IsReclaimed()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.SetOrganizations(organization);
        DataSubjectRequest request = await this.QueueExportAsync(organization).ConfigureAwait(true);
        _ = await _store.SaveAsync(request with { Status = DataSubjectRequestStatus.Running, LockedUntil = s_now.AddMinutes(-1), Attempts = 1 }, null).ConfigureAwait(true);

        await this.Worker(this.Runner(_writer)).TickAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, (await _store.GetAsync(organization, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task FiveFailures_MarksFailed()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.SetOrganizations(organization);
        _writer.PutSucceeds = false;
        DataSubjectRequest request = await this.QueueExportAsync(organization).ConfigureAwait(true);
        DataSubjectWorker worker = this.Worker(this.Runner(_writer));

        for (int i = 0; i < DataSubjectPolicy.MaxAttempts; i++)
        {
            _time.Advance(TimeSpan.FromHours(2));
            await worker.TickAsync(CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Equal(DataSubjectRequestStatus.Failed, (await _store.GetAsync(organization, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task NoSidecarWriter_LeavesRequestQueuedWithBackoff()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.SetOrganizations(organization);
        DataSubjectRequest request = await this.QueueExportAsync(organization).ConfigureAwait(true);

        await this.Worker(this.Runner(new UnavailableStoredObjectWriter())).TickAsync(CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await _store.GetAsync(organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Queued, after.Status);
        Assert.True(after.NextAttemptAt > s_now);
    }

    [Fact]
    public async Task FailingOrganization_DoesNotBlockTheNext()
    {
        OrganizationId bad = OrganizationId.NewVersion7();
        OrganizationId good = OrganizationId.NewVersion7();
        this.SetOrganizations(bad, good);
        _ = await this.QueueExportAsync(bad).ConfigureAwait(true);
        _ = await this.QueueExportAsync(good).ConfigureAwait(true);
        _store.FailNext("complete-export", new InvalidOperationException("boom"));

        await this.Worker(this.Runner(_writer)).TickAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, this.Count(good, DataSubjectRequestStatus.Completed));
        Assert.Equal(1, this.Count(bad, DataSubjectRequestStatus.Queued));
    }

    [Fact]
    public async Task Run_TicksAtPollInterval_ViaFakeTimeProvider()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.SetOrganizations(organization);
        _ = await this.QueueExportAsync(organization).ConfigureAwait(true);
        using SemaphoreSlim tickStarted = new(0);
        _ = _organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = tickStarted.Release();
            return Task.FromResult<IReadOnlyList<OrganizationId>>([organization]);
        });
        using CancellationTokenSource cts = new();
        Task run = this.Worker(this.Runner(_writer)).RunAsync(cts.Token);

        Assert.Equal(TimeSpan.FromSeconds(10), Assert.Single(_time.TimerPeriods));
        _time.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(0, this.Count(organization, DataSubjectRequestStatus.Completed));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await tickStarted.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true), "Timed out waiting for the first tick.");

        // Ticks are sequential, so the start of the second one means the first one has finished.
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.True(await tickStarted.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true), "Timed out waiting for the second tick.");

        Assert.Equal(1, this.Count(organization, DataSubjectRequestStatus.Completed));
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    [Fact]
    public async Task LogMessages_ContainNoPii()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.SetOrganizations(organization);
        _writer.PutSucceeds = false;
        _ = await this.QueueExportAsync(organization).ConfigureAwait(true);
        DataSubjectWorker worker = this.Worker(this.Runner(_writer));

        // A failed export (writer refuses), then a thrown store error whose message echoes PII.
        await worker.TickAsync(CancellationToken.None).ConfigureAwait(true);
        _writer.PutSucceeds = true;
        _time.Advance(TimeSpan.FromHours(2));
        _store.FailNext("complete-export", new InvalidOperationException(CanaryName + " " + CanaryEmail));
        await worker.TickAsync(CancellationToken.None).ConfigureAwait(true);
        _ = _organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<OrganizationId>>(_ => throw new InvalidOperationException(CanaryName + " " + CanaryEmail));
        await worker.TickAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.NotEmpty(_logger.Entries);
        foreach (string entry in _logger.Entries)
        {
            Assert.DoesNotContain("PiiCanary", entry, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("example.test", entry, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void SetOrganizations(params OrganizationId[] ids)
        => _ = _organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(ids);

    private int Count(OrganizationId organization, DataSubjectRequestStatus status)
        => _store.Requests.Count(r => r.OrganizationId == organization && r.Status == status);

    private async Task<DataSubjectRequest> QueueExportAsync(OrganizationId organization)
    {
        MemberId subject = MemberId.NewVersion7();
        _store.SeedProfile(
            organization,
            new DataSubjectExportProfile(subject.Value, CanaryName, CanaryEmail, string.Empty, string.Empty, 0, 0, 0, 0, 2, [], s_now, null, null, null, null));
        DataSubjectRequest request = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = DataSubjectRequestKind.Export,
            SubjectMemberId = subject,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = MemberId.NewVersion7(),
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };
        _ = await _store.InsertAsync(request, null).ConfigureAwait(false);
        return request;
    }

    private DataSubjectJobRunner Runner(IStoredObjectWriter writer)
        => new(
            _store,
            _store,
            new DataSubjectExportBuilder(_store, _time),
            new DataSubjectErasureRunner(_store, _store, _store, Substitute.For<ISessionRealtimeControl>(), _time),
            writer,
            _time,
            new DataSubjectSettings(),
            _logger);

    private DataSubjectWorker Worker(DataSubjectJobRunner runner)
        => new(_organizations, runner, DataSubjectOptions.Parse(null, null, null, null), _time, _logger);

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<string> _entries = [];

        public IReadOnlyList<string> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string text = formatter(state, exception);
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                text += " " + string.Join(' ', pairs.Select(static p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}={p.Value}")));
            }

            lock (_entries)
            {
                _entries.Add(text + " " + exception);
            }
        }
    }
}
