// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Push;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

namespace Nx.Infrastructure.Persistence.Push;

/// <summary>
/// PostgreSQL implementation of <see cref="IPushDeliveryStore"/> and <see cref="IPushDeviceRegistry"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresPushDeliveryStore : IPushDeliveryStore, IPushDeviceRegistry
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresPushDeliveryStore"/>.</summary>
    public PostgresPushDeliveryStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(PushSql.ListOrganizationIds, connection);
            List<OrganizationId> ids = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ids.Add(new OrganizationId(reader.GetGuid(0)));
                }
            }

            return ids;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PushJob>> ClaimPushJobsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<NotificationOutboxEntry> entries = [];
            using (NpgsqlCommand claim = new(PushSql.ClaimPushJobs, session.Connection, session.Transaction))
            {
                Add(claim, organizationId.Value);
                Add(claim, _timeProvider.GetUtcNow());
                Add(claim, limit);

                NpgsqlDataReader reader = await claim.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        entries.Add(new NotificationOutboxEntry
                        {
                            OrganizationId = new OrganizationId(reader.GetGuid(0)),
                            Id = reader.GetGuid(1),
                            MemberId = new MemberId(reader.GetGuid(2)),
                            // A row about an announcement or a customer conversation has no room and no message.
                            RoomId = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false) ? RoomId.Empty : new RoomId(reader.GetGuid(3)),
                            RoomSeq = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false) ? 0 : reader.GetInt64(4),
                            Reason = (NotificationReason)reader.GetInt16(5),
                            Attempts = reader.GetInt16(6),
                            ConversationId = await reader.IsDBNullAsync(7, ct).ConfigureAwait(false) ? Guid.Empty : reader.GetGuid(7),
                        });
                    }
                }
            }

            Dictionary<Guid, List<PushDeviceRecord>> devicesByMember = [];
            if (entries.Count > 0)
            {
                HashSet<Guid> memberIds = [];
                foreach (NotificationOutboxEntry entry in entries)
                {
                    _ = memberIds.Add(entry.MemberId.Value);
                }

                Guid[] members = [.. memberIds];
                using NpgsqlCommand devices = new(PushSql.ListActiveDevicesForMembers, session.Connection, session.Transaction);
                Add(devices, organizationId.Value);
                Add(devices, _timeProvider.GetUtcNow());
                Add(devices, members);

                NpgsqlDataReader reader = await devices.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        PushDeviceRecord device = await ReadDeviceAsync(reader, ct).ConfigureAwait(false);
                        if (!devicesByMember.TryGetValue(device.MemberId.Value, out List<PushDeviceRecord>? list))
                        {
                            list = [];
                            devicesByMember[device.MemberId.Value] = list;
                        }

                        list.Add(device);
                    }
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);

            List<PushJob> jobs = new(entries.Count);
            foreach (NotificationOutboxEntry entry in entries)
            {
                IReadOnlyList<PushDeviceRecord> targets = devicesByMember.TryGetValue(entry.MemberId.Value, out List<PushDeviceRecord>? found)
                    ? found
                    : [];
                jobs.Add(new PushJob { Entry = entry, Devices = targets });
            }

            return jobs;
        }
    }

    /// <inheritdoc />
    public async Task RecordPushOutcomesAsync(OrganizationId organizationId, IReadOnlyList<PushJobOutcome> outcomes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        if (outcomes.Count == 0)
        {
            return;
        }

        List<Guid> sent = [];
        List<Guid> terminalIds = [];
        List<short> terminalStates = [];
        List<string> terminalCodes = [];
        List<Guid> retryIds = [];
        List<DateTimeOffset> retryDue = [];
        List<string> retryCodes = [];
        HashSet<Guid> invalidated = [];

        foreach (PushJobOutcome outcome in outcomes)
        {
            switch (outcome.State)
            {
                case PushDeliveryState.Sent:
                    sent.Add(outcome.OutboxId);
                    break;
                case PushDeliveryState.Pending:
                    if (outcome.DueAt is not { } due)
                    {
                        throw new ArgumentException("A Pending (retry) outcome requires DueAt.", nameof(outcomes));
                    }

                    retryIds.Add(outcome.OutboxId);
                    retryDue.Add(due.ToUniversalTime());
                    retryCodes.Add(Truncate(outcome.FailureCode));
                    break;
                case PushDeliveryState.Failed:
                case PushDeliveryState.NoDevice:
                    terminalIds.Add(outcome.OutboxId);
                    terminalStates.Add((short)outcome.State);
                    terminalCodes.Add(Truncate(outcome.FailureCode));
                    break;
                case PushDeliveryState.Sending:
                default:
                    throw new ArgumentException("Outcome state must be Sent, Pending, Failed or NoDevice.", nameof(outcomes));
            }

            foreach (Guid deviceId in outcome.InvalidatedDeviceIds)
            {
                _ = invalidated.Add(deviceId);
            }
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            bool first = true;
            if (sent.Count > 0)
            {
                first = await RunBatchStatementAsync(session, first, PushSql.MarkPushJobsSent, ct, organizationId.Value, sent.ToArray(), now).ConfigureAwait(false);
            }

            if (terminalIds.Count > 0)
            {
                first = await RunBatchStatementAsync(session, first, PushSql.MarkPushJobsTerminal, ct, organizationId.Value, terminalIds.ToArray(), terminalStates.ToArray(), terminalCodes.ToArray()).ConfigureAwait(false);
            }

            if (retryIds.Count > 0)
            {
                first = await RunBatchStatementAsync(session, first, PushSql.RetryPushJobs, ct, organizationId.Value, retryIds.ToArray(), retryDue.ToArray(), retryCodes.ToArray()).ConfigureAwait(false);
            }

            if (invalidated.Count > 0)
            {
                _ = await RunBatchStatementAsync(session, first, PushSql.InvalidateDevices, ct, organizationId.Value, Enumerable.ToArray(invalidated), now).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(device.Token);
        if (device.Provider == PushProvider.Wns && !WnsChannelUri.IsValid(device.Token))
        {
            throw new ArgumentException("WNS channel URI must be https on *.notify.windows.com.", nameof(device));
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, device.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(PushSql.UpsertDevice);
            Add(first, device.OrganizationId.Value);
            Add(first, device.Id == Guid.Empty ? Guid.CreateVersion7() : device.Id);
            Add(first, device.MemberId.Value);
            Add(first, device.DeviceSessionId);
            Add(first, (short)device.Provider);
            Add(first, (short)device.Platform);
            Add(first, device.Token);
            Add(first, device.AppId ?? string.Empty);
            Add(first, string.IsNullOrWhiteSpace(device.Locale) ? "vi-VN" : device.Locale);
            Add(first, _timeProvider.GetUtcNow());

            PushDeviceRecord saved;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                saved = await ReadDeviceAsync(reader, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        => this.ExecuteCountAsync(organizationId, PushSql.InvalidateDevicesForSession, ct, deviceSessionId, _timeProvider.GetUtcNow());

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(deviceSessionIds);
        if (deviceSessionIds.Count == 0)
        {
            return Task.FromResult(0);
        }

        Guid[] guids = [.. deviceSessionIds.Select(static d => d.Value)];

        return this.ExecuteCountAsync(organizationId, PushSql.InvalidateDevicesForSessions, ct, guids, _timeProvider.GetUtcNow());
    }

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.ExecuteCountAsync(organizationId, PushSql.InvalidateDevicesForMember, ct, memberId.Value, _timeProvider.GetUtcNow());

    /// <inheritdoc />
    public async Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
        => await this.ExecuteCountAsync(organizationId, PushSql.InvalidateOwnedDevice, ct, deviceId, memberId.Value, _timeProvider.GetUtcNow()).ConfigureAwait(false) > 0;

    /// <inheritdoc />
    public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxActive);
        return this.ExecuteCountAsync(organizationId, PushSql.TrimActiveDevices, ct, memberId.Value, _timeProvider.GetUtcNow(), (long)maxActive);
    }

    private static async ValueTask<PushDeviceRecord> ReadDeviceAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            MemberId = new MemberId(reader.GetGuid(2)),
            DeviceSessionId = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false),
            Provider = (PushProvider)reader.GetInt16(4),
            Platform = (PushPlatform)reader.GetInt16(5),
            Token = reader.GetString(6),
            AppId = reader.GetString(7),
            Locale = reader.GetString(8),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
            UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            InvalidatedAt = await reader.ReadNullableDateTimeOffsetAsync(11, ct).ConfigureAwait(false),
        };

    private static string Truncate(string? error)
        => string.IsNullOrEmpty(error) ? string.Empty : error.Length <= 200 ? error : error[..200];

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    /// <summary>Runs one outcome statement; the first statement of the session carries the tenant pin, later ones reuse the pinned transaction. Returns <see langword="false"/> (the next "first" flag).</summary>
    private static async Task<bool> RunBatchStatementAsync(OrganizationDbSession session, bool first, string sql, CancellationToken ct, params object[] args)
    {
        if (first)
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(sql);
            foreach (object arg in args)
            {
                Add(command, arg);
            }

            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
        }
        else
        {
            using NpgsqlCommand command = new(sql, session.Connection, session.Transaction);
            foreach (object arg in args)
            {
                Add(command, arg);
            }

            _ = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<PushRecoveryResult> RecoverPushJobsAsync(OrganizationId organizationId, TimeSpan staleClaimAge, TimeSpan maxJobAge, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxJobAge.TotalSeconds);
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(PushSql.ReleaseStaleClaims);
            Add(first, organizationId.Value);
            Add(first, (_timeProvider.GetUtcNow() - staleClaimAge).ToUniversalTime());
            Add(first, PushDeliveryPolicy.MaxAttempts);
            int released = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);

            int expired;
            using (NpgsqlCommand expire = new(PushSql.ExpireStalePushJobs, session.Connection, session.Transaction))
            {
                Add(expire, organizationId.Value);
                Add(expire, maxJobAge.TotalSeconds);
                expired = await expire.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new PushRecoveryResult(released, expired);
        }
    }

    private async Task<int> ExecuteCountAsync(OrganizationId organizationId, string sql, CancellationToken ct, params object[] args)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
            Add(first, organizationId.Value);
            foreach (object arg in args)
            {
                Add(first, arg);
            }

            int rows = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }
}
