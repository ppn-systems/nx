// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Storage;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Storage sums and limit on real PostgreSQL through the row-level-security bound runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresStorageUsageStoreIntegrationTests : IAsyncLifetime
{
    private const int Pending = 1;
    private const int Committed = 2;
    private const int PendingDelete = 3;
    private const int Recalled = 4;

    private static readonly DateTimeOffset s_firstMonth = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private SendPathHarness _db = null!;
    private PostgresStorageUsageStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresStorageUsageStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Figures_CountEveryFileOnce_AndNameOnlyRoomsTheCallerMayKnow()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("use", 2).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> others) = await _db.SeedOrganizationAsync("other", 1).ConfigureAwait(true);
        MemberId caller = members[0];
        MemberId colleague = members[1];
        Guid open = await this.RoomAsync(organization, 2, "Open", colleague).ConfigureAwait(true);
        Guid mine = await this.RoomAsync(organization, 3, "Mine", colleague, caller).ConfigureAwait(true);
        Guid secret = await this.RoomAsync(organization, 3, "Secret", colleague).ConfigureAwait(true);
        Guid direct = await this.RoomAsync(organization, 1, null, colleague, caller).ConfigureAwait(true);
        Guid foreign = await this.RoomAsync(other, 2, "Foreign", others[0]).ConfigureAwait(true);

        // A forwarded file: two rows, one object key, counted once for the first sender and room.
        await this.ObjectAsync(organization, "forwarded", 1000, 4, Committed, caller, open, "2026-03-05").ConfigureAwait(true);
        await this.ObjectAsync(organization, "forwarded", 1000, 4, Committed, colleague, mine, "2026-04-05").ConfigureAwait(true);
        await this.ObjectAsync(organization, "mine", 200, 4, Committed, caller, mine, "2026-04-06").ConfigureAwait(true);
        await this.ObjectAsync(organization, "secret", 300, 4, Committed, colleague, secret, "2026-04-07").ConfigureAwait(true);
        await this.ObjectAsync(organization, "direct", 40, 4, Committed, caller, direct, "2026-04-08").ConfigureAwait(true);
        await this.ObjectAsync(organization, "pending", 5, 4, Pending, caller, open, "2026-04-09").ConfigureAwait(true);
        await this.ObjectAsync(organization, "recalled", 60, 4, Recalled, caller, open, "2026-04-10").ConfigureAwait(true);
        await this.ObjectAsync(organization, "purged", 7, 4, PendingDelete, caller, open, "2026-04-11").ConfigureAwait(true);
        await this.ObjectAsync(organization, "customer", 500, (int)StorageObjectPurpose.OmniMedia, Committed, null, null, "2025-11-30").ConfigureAwait(true);
        await this.ObjectAsync(organization, "export", 800, (int)StorageObjectPurpose.DataExport, Committed, caller, null, "2026-04-12").ConfigureAwait(true);
        await this.ObjectAsync(other, "foreign", 99999, 4, Committed, others[0], foreign, "2026-04-12").ConfigureAwait(true);

        StorageUsageFigures figures = await this.FiguresAsync(organization, caller).ConfigureAwait(true);

        Assert.Equal(1000 + 200 + 300 + 40 + 5 + 60 + 7 + 500 + 800, figures.TotalBytes);
        Assert.Equal(5, figures.PendingBytes);
        Assert.Equal(67, figures.WaitingBytes);
        StorageAdmissionSum admission = await _store
            .GetAdmissionSumAsync(organization, new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), default)
            .ConfigureAwait(true);
        Assert.Equal(figures.TotalBytes - figures.PendingBytes, admission.StoredBytes);
        Assert.Equal([(caller, 5L)], admission.Pending.Select(static p => (p.UploaderId, p.SizeBytes)));
        Assert.Empty((await _store.GetAdmissionSumAsync(organization, _db.Now.AddYears(1), default).ConfigureAwait(true)).Pending);
        Assert.Equal(
            [(StorageObjectPurpose.ChatAttachment, 1545L), (StorageObjectPurpose.DataExport, 800L), (StorageObjectPurpose.OmniMedia, 500L)],
            figures.Purposes.Select(static p => (p.Purpose, p.SizeBytes)));
        Assert.Equal(
            [("2026-03", 1000L), ("2026-04", 200L + 300 + 40 + 5 + 800)],
            figures.Months.Select(static m => (m.MonthStartUtc.ToString("yyyy-MM", CultureInfo.InvariantCulture), m.SizeBytes)));
        Assert.Equal([1245L, 300L], figures.Members.Select(static m => m.SizeBytes));
        Assert.Equal([("Open", 1005L), ("Mine", 200L)], figures.Rooms.Select(static r => (r.Name, r.SizeBytes)));
        Assert.Equal(300, figures.OtherRoomBytes);
        Assert.Equal(40, figures.DirectMessageBytes);

        StorageUsageFigures outsider = await this.FiguresAsync(organization, MemberId.NewVersion7()).ConfigureAwait(true);
        Assert.Equal(["Open"], outsider.Rooms.Select(static r => r.Name));
        Assert.Equal(500, outsider.OtherRoomBytes);
    }

    [Fact]
    public async Task Sum_FallsWhenPurgedRowsAreRemoved()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("purge", 1).ConfigureAwait(true);
        await this.ObjectAsync(organization, "keep", 10, 4, Committed, members[0], null, "2026-04-01").ConfigureAwait(true);
        await this.ObjectAsync(organization, "gone", 90, 4, PendingDelete, members[0], null, "2026-04-01").ConfigureAwait(true);
        Assert.Equal(100, await this.StoredAsync(organization).ConfigureAwait(true));

        await _db.ExecAdminAsync($"DELETE FROM storage_object WHERE organization_id = '{organization.Value}' AND status = 3;").ConfigureAwait(true);

        Assert.Equal(10, await this.StoredAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMediaAndExports_AreStoredAndCounted_PastTheLimit()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("full", 1).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _store.SetLimitAsync(organization, members[0], 1, static _ => "{}", _db.Now, default).ConfigureAwait(true));
        StorageObjectRecord Object(StorageObjectPurpose purpose, MemberId? uploader)
        {
            Guid id = Guid.CreateVersion7();
            return new StorageObjectRecord
            {
                OrganizationId = organization,
                Id = new StorageObjectId(id),
                UploaderId = uploader ?? default,
                Purpose = purpose,
                ObjectKey = $"{organization.Value}/{id}",
                OriginalFileName = "f",
                ContentType = "text/plain",
                SizeBytes = 100,
                Status = StorageObjectStatus.Pending,
                CreatedAt = _db.Now,
            };
        }

        await new PostgresMediaObjectStore(_db.Runtime).InsertOmniMediaObjectAsync(organization, Object(StorageObjectPurpose.OmniMedia, null), default).ConfigureAwait(true);
        await new PostgresDataSubjectRequestStore(_db.Runtime).EnsureExportObjectAsync(Object(StorageObjectPurpose.DataExport, members[0]), default).ConfigureAwait(true);

        // The customer file is stored. The export is unfinished until the Host has written it.
        StorageAdmissionSum sum = await _store.GetAdmissionSumAsync(organization, _db.Now.AddMinutes(-1), default).ConfigureAwait(true);
        Assert.Equal(100, sum.StoredBytes);
        Assert.Equal([(members[0], 100L)], sum.Pending.Select(static p => (p.UploaderId, p.SizeBytes)));
    }

    [Fact]
    public async Task Limit_IsStoredPerOrganization_AndAuditedOnlyOnAChange()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("limit", 1).ConfigureAwait(true);
        (OrganizationId other, _) = await _db.SeedOrganizationAsync("limit2", 1).ConfigureAwait(true);
        List<long?> olds = [];
        string Detail(long? old)
        {
            olds.Add(old);
            return "{}";
        }

        Assert.Null(await _store.GetLimitAsync(organization, default).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _store.SetLimitAsync(organization, members[0], 500, Detail, _db.Now, default).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _store.SetLimitAsync(organization, members[0], 500, Detail, _db.Now, default).ConfigureAwait(true));
        Assert.Equal(500, await _store.GetLimitAsync(organization, default).ConfigureAwait(true));
        Assert.Null(await _store.GetLimitAsync(other, default).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _store.SetLimitAsync(organization, members[0], null, Detail, _db.Now, default).ConfigureAwait(true));
        Assert.Null(await _store.GetLimitAsync(organization, default).ConfigureAwait(true));

        Assert.Equal([null, 500L], olds);
        Assert.Equal(2L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{organization.Value}' AND action = {(int)AuditAction.StorageLimitChanged};").ConfigureAwait(true));
    }

    // Through the service, which names the rooms for the caller and folds the rest.
    private async Task<StorageUsageFigures> FiguresAsync(OrganizationId organization, MemberId caller)
    {
        StorageUsageSums sums = await _store.GetUsageAsync(organization, s_firstMonth, default).ConfigureAwait(false);
        StorageHolderNames names = await _store
            .GetHolderNamesAsync(organization, caller, [.. sums.Members.Select(static m => m.Id)], [.. sums.Rooms.Select(static r => r.Id)], default)
            .ConfigureAwait(false);
        StorageHolderUsage[] rooms = [.. sums.Rooms.Where(r => names.Rooms.ContainsKey(r.Id)).Select(r => new StorageHolderUsage(names.Rooms[r.Id], r.SizeBytes))];
        return new StorageUsageFigures(
            sums.TotalBytes,
            sums.PendingBytes,
            sums.WaitingBytes,
            sums.DirectMessageBytes,
            sums.Rooms.Sum(static r => r.SizeBytes) - rooms.Sum(static r => r.SizeBytes),
            sums.Purposes,
            sums.Months,
            [.. sums.Members.Select(m => new StorageHolderUsage(names.Members[m.Id], m.SizeBytes))],
            rooms);
    }

    private async Task<long> StoredAsync(OrganizationId organization)
        => (await _store.GetAdmissionSumAsync(organization, _db.Now, default).ConfigureAwait(false)).StoredBytes;

    private async Task<Guid> RoomAsync(OrganizationId organization, int kind, string? name, params MemberId[] members)
    {
        Guid room = Guid.CreateVersion7();
        Guid[] ordered = [.. members.Select(static m => m.Value).Order()];
        string pair = kind == 1 ? $"'{ordered[0]}', '{ordered[^1]}'" : "NULL, NULL";
        await _db.ExecAdminAsync($"INSERT INTO room (organization_id, id, kind, name, dm_low, dm_high, created_by) VALUES ('{organization.Value}', '{room}', {kind}, {(name is null ? "NULL" : $"'{name}'")}, {pair}, '{members[0].Value}');").ConfigureAwait(false);
        foreach (MemberId member in members)
        {
            await _db.ExecAdminAsync($"INSERT INTO room_member (organization_id, room_id, member_id) VALUES ('{organization.Value}', '{room}', '{member.Value}');").ConfigureAwait(false);
        }

        return room;
    }

    private Task ObjectAsync(OrganizationId organization, string key, long size, int purpose, int status, MemberId? uploader, Guid? room, string createdOn)
        => _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at)
            VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', {(uploader is { } u ? $"'{u.Value}'" : "NULL")}, {(room is { } r ? $"'{r}'" : "NULL")},
                    {purpose}, '{organization.Value}/{key}', 'f', 'text/plain', {size}, {status}, '{createdOn}T10:00:00Z');
            """);
}
