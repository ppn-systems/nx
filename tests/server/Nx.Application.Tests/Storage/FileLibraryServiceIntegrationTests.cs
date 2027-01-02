// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Storage;
using Nx.Server.TestDoubles.Identity;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>The file library over PostgreSQL: what is listed, what stays closed, and what each view writes to the audit log.</summary>
[Trait("Category", "Integration")]
public sealed class FileLibraryServiceIntegrationTests : IAsyncLifetime
{
    private const string Phone = "0900000000";
    private const string Secret = "closed-name";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly RecordingLinks _links = new();

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnectionString = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        _runtime = PostgresDataSourceFactory.Create(new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        }.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("admin")]
    [InlineData("delete")]
    public async Task WithoutTheRight_NothingIsAnswered_NothingAudited_NothingSigned(string who)
    {
        ArgumentNullException.ThrowIfNull(who);
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext caller = Caller(a, who);

        Assert.Equal(OpStatus.Forbidden, (await service.ListAsync(caller, Filter()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.GetFiguresAsync(caller).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.IssueLinksAsync(caller, [a.Public], LibraryLinkIntent.Open).ConfigureAwait(true)).Status);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true));
        Assert.Empty(_links.Signed);
    }

    [Fact]
    public async Task TheList_HoldsEveryStoredFileOfTheOrganizationOnly_WithItsPlace()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Library b = await this.SeedAsync().ConfigureAwait(true);
        // The same stored bytes under another organization are not "also elsewhere" for this one.
        await this.ExecAsync($"UPDATE storage_object SET object_key = 'shared' WHERE id IN ('{a.Public}', '{b.Public}')").ConfigureAwait(true);

        Dictionary<Guid, LibraryFileRow> rows = await this.RowsAsync(this.Service(), Caller(a, "reader")).ConfigureAwait(true);

        Assert.Equal(
            new[]
            {
                a.Public, a.Private, a.Direct, a.Forward, a.NoPlace, a.Unused, a.Customer, a.GroupMember, a.Avatar, a.Export,
                a.Staff, a.Sealed,
            }.Order(),
            rows.Keys.Order());
        Assert.Equal(LibraryPlace.Channel, rows[a.Public].Place);
        Assert.Equal(LibraryPlace.Channel, rows[a.Private].Place);
        Assert.Equal(LibraryPlace.Direct, rows[a.Direct].Place);
        Assert.Equal(LibraryPlace.Unused, rows[a.NoPlace].Place);
        Assert.Equal(LibraryPlace.Unused, rows[a.Unused].Place);
        Assert.Equal(LibraryPlace.Customer, rows[a.Customer].Place);
        Assert.Equal(LibraryPlace.Customer, rows[a.GroupMember].Place);
        Assert.Equal(LibraryPlace.Profile, rows[a.Avatar].Place);
        Assert.Equal(LibraryPlace.DataExport, rows[a.Export].Place);
        Assert.Equal(LibraryPlace.StaffRecord, rows[a.Staff].Place);
        Assert.False(rows[a.Public].IsAlsoElsewhere);

        foreach (Guid id in new[] { a.Export, a.Staff })
        {
            LibraryFileRow row = rows[id];
            Assert.Equal((string.Empty, string.Empty, string.Empty, Guid.Empty, false), (row.FileName, row.SenderName, row.PlaceName, row.SenderId, row.MayOpen));
            Assert.Equal((string.Empty, 0, 0, false), (row.ContentType, row.Width, row.Height, row.IsAlsoElsewhere));
        }

        // A customer's name that is a phone number is masked; a member of a customer group has no name and no id.
        Assert.True(rows[a.Customer].SenderIsCustomer);
        Assert.DoesNotContain(Phone, rows[a.Customer].SenderName + rows[a.Customer].PlaceName, StringComparison.Ordinal);
        LibraryFileRow member = rows[a.GroupMember];
        Assert.True(member.SenderIsGroupMember);
        Assert.Equal((Guid.Empty, string.Empty), (member.SenderId, member.SenderName));
    }

    [Fact]
    public async Task AMessageWhoseFileWasRemoved_DoesNotHoldItInTheList()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        await this.ExecAsync($"UPDATE message SET attachment_removed_at = now() WHERE attachment_object_id = '{a.Public}'").ConfigureAwait(true);

        Dictionary<Guid, LibraryFileRow> rows = await this.RowsAsync(this.Service(), Caller(a, "reader")).ConfigureAwait(true);

        Assert.DoesNotContain(a.Public, rows.Keys);
        Assert.Contains(a.Private, rows.Keys);
    }

    [Fact]
    public async Task ClosedFiles_AreListedWithoutNameOrPlaceDetail()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        // What happened to a closed room is not told either.
        await this.ExecAsync(
            $"UPDATE room SET closed_at = now(), archived_at = now() WHERE organization_id = '{a.Id.Value}' AND kind <> {(int)RoomKind.PublicChannel}").ConfigureAwait(true);
        Dictionary<Guid, LibraryFileRow> rows = await this.RowsAsync(this.Service(), Caller(a, "reader")).ConfigureAwait(true);

        foreach (Guid id in new[] { a.Private, a.Direct, a.NoPlace, a.Sealed })
        {
            LibraryFileRow row = rows[id];
            Assert.False(row.MayOpen);
            Assert.Equal(
                (string.Empty, string.Empty, string.Empty, 0, 0, false, false, Guid.Empty, Guid.Empty),
                (row.FileName, row.ContentType, row.PlaceName, row.Width, row.Height, row.HasText, row.IsAlsoElsewhere, row.MessageId, row.PlaceId));
            Assert.Equal((false, false), (row.PlaceIsArchived, row.PlaceIsDeleted));
            Assert.Equal(100, row.SizeBytes);
        }

        Assert.Equal(a.Actor, rows[a.Direct].SenderId);
        Assert.Equal("Actor", rows[a.Direct].SenderName);
        // The same bytes forwarded into a public channel have their own row and open there.
        Assert.True(rows[a.Forward].MayOpen);
        Assert.Equal("forwarded", rows[a.Forward].FileName);
        Assert.True(rows[a.Forward].IsAlsoElsewhere);
        Assert.True(rows[a.Public].MayOpen);
        Assert.Equal("public-channel", rows[a.Public].PlaceName);
    }

    [Theory]
    [InlineData("reader", false)]
    [InlineData("reader+rooms", true)]
    public async Task APrivateChannel_IsNamedOnlyToWhoAdministersRooms_AndNotOnceDeleted(string who, bool named)
    {
        ArgumentNullException.ThrowIfNull(who);
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext caller = Caller(a, who);

        await this.ExecAsync($"UPDATE room SET closed_at = now() WHERE id = '{a.PrivateRoom}'").ConfigureAwait(true);
        LibraryFileRow row = (await this.RowsAsync(service, caller).ConfigureAwait(true))[a.Private];
        Assert.False(row.PlaceIsArchived);
        Assert.Equal(named ? "private-channel" : string.Empty, row.PlaceName);
        Assert.Equal(named ? a.PrivateRoom : Guid.Empty, row.PlaceId);
        Assert.Equal(string.Empty, row.FileName);
        LibraryFigures figures = (await service.GetFiguresAsync(caller).ConfigureAwait(true)).Figures!;
        Assert.Equal(named, figures.Places.Any(static p => p.Name == "private-channel"));

        await this.ExecAsync($"UPDATE room SET archived_at = now() WHERE id = '{a.PrivateRoom}'").ConfigureAwait(true);
        Assert.Equal(string.Empty, (await this.RowsAsync(service, caller).ConfigureAwait(true))[a.Private].PlaceName);
    }

    [Fact]
    public async Task ClosedFiles_StaffRecordsAndExports_AreRefusedForEveryIntent_ForTheOwnerToo_AndTheRefusalIsAudited()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        long refusals = 0;

        foreach (string who in new[] { "reader", "owner", "reader+rooms" })
        {
            foreach (Guid id in new[] { a.Private, a.Direct, a.NoPlace, a.Sealed, a.Export, a.Staff })
            {
                foreach (LibraryLinkIntent intent in Enum.GetValues<LibraryLinkIntent>())
                {
                    LibraryLinksOutcome outcome = await service.IssueLinksAsync(Caller(a, who), [id], intent).ConfigureAwait(true);
                    LibraryLinkResult result = Assert.Single(outcome.Links);
                    Assert.Equal((OpStatus.Forbidden, string.Empty, string.Empty, string.Empty), (result.Status, result.Url, result.FileName, result.SenderName));
                    refusals++;
                }
            }
        }

        Assert.Empty(_links.Signed);
        Assert.Equal(
            refusals,
            await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)AuditAction.FileLinksGiven} AND detail_json ? 'refusedCount'").ConfigureAwait(true));
        Assert.Equal(refusals, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheKindOfTheRoomNow_Decides()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");
        Assert.Equal(OpStatus.Ok, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE room SET kind = {(int)RoomKind.PrivateChannel} WHERE id = '{a.PublicRoom}'").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
        Assert.Equal(string.Empty, (await this.RowsAsync(service, reader).ConfigureAwait(true))[a.Public].FileName);
    }

    [Fact]
    public async Task OpeningDownloadingAndTiles_WriteTheSenderAndIdsOnly()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");

        LibraryLinksOutcome tiles = await service.IssueLinksAsync(reader, [a.Public, a.Forward, a.Customer], LibraryLinkIntent.Tiles).ConfigureAwait(true);
        Assert.All(tiles.Links, static l => Assert.Equal((OpStatus.Ok, string.Empty, string.Empty), (l.Status, l.FileName, l.SenderName)));
        // One row for each sender of the batch, the member as target.
        Assert.Equal(2L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE target_member_id = '{a.Actor}'").ConfigureAwait(true));

        LibraryLinkResult opened = Assert.Single((await service.IssueLinksAsync(reader, [a.GroupMember], LibraryLinkIntent.Open).ConfigureAwait(true)).Links);
        Assert.Equal(("group-file", "Group Person"), (opened.FileName, opened.SenderName));
        Assert.Equal(OpStatus.Ok, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Download).ConfigureAwait(true));
        Assert.Equal(
            1L,
            await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)AuditAction.FileDownloaded} AND target_member_id = '{a.Actor}' AND detail_json->>'objectId' = '{a.Public}'").ConfigureAwait(true));

        await this.ExecAsync($"UPDATE room SET sharing_blocked = true WHERE id = '{a.PublicRoom}'").ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Download).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));

        _ = await service.ListAsync(reader, Filter()).ConfigureAwait(true);
        string everything = await this.ScalarAsync<string>("SELECT string_agg(COALESCE(detail_json::text, ''), ' ') FROM audit_log").ConfigureAwait(true);
        foreach (string personal in new[] { "forwarded", "group-file", "public-file", "Group Person", Phone, Secret, "http" })
        {
            Assert.DoesNotContain(personal, everything, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AGroupMembersNameThatIsAPhoneNumber_IsMaskedInTheOpeningReply()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_message SET sender_display_name = '{Phone}' WHERE attachment_object_id = '{a.GroupMember}'").ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");

        foreach (LibraryLinkIntent intent in new[] { LibraryLinkIntent.Open, LibraryLinkIntent.Download })
        {
            LibraryLinkResult result = Assert.Single((await service.IssueLinksAsync(reader, [a.GroupMember], intent).ConfigureAwait(true)).Links);
            Assert.Equal(OpStatus.Ok, result.Status);
            Assert.NotEqual(string.Empty, result.SenderName);
            Assert.DoesNotContain(Phone, result.SenderName, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task APageAndTheFigures_AreAuditedWithNumbers_AlsoFromTheCache()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");

        _ = await service.ListAsync(reader, Filter()).ConfigureAwait(true);
        Assert.Equal(
            "12|1",
            await this.ScalarAsync<string>($"SELECT (detail_json->>'count') || '|' || (detail_json->>'fromDirect') FROM audit_log WHERE action = {(int)AuditAction.FileListViewed}").ConfigureAwait(true));

        LibraryFiguresOutcome first = await service.GetFiguresAsync(reader).ConfigureAwait(true);
        LibraryFiguresOutcome second = await service.GetFiguresAsync(reader).ConfigureAwait(true);
        Assert.Equal(first.ReadAt, second.ReadAt);
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)AuditAction.FileFiguresViewed}").ConfigureAwait(true));

        LibraryFigures figures = first.Figures!;
        // Twelve rows of the list, of which two hold the same bytes.
        Assert.Equal(11, figures.Totals.Sum(static t => t.Count));
        LibraryPlaceSum direct = Assert.Single(figures.Places, static p => p.Place == LibraryPlace.Direct);
        Assert.Equal((Guid.Empty, string.Empty), (direct.PlaceId, direct.Name));
        LibrarySenderSum group = Assert.Single(figures.Senders, static s => s.IsGroupMember);
        Assert.Equal((a.GroupConversation, string.Empty), (group.SenderId, group.Name));
        Assert.DoesNotContain(figures.Senders, static s => s.Name.Contains("Group Person", StringComparison.Ordinal) || s.Name.Contains(Phone, StringComparison.Ordinal));
        Assert.DoesNotContain(figures.Places, static p => p.Name.Contains(Phone, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoLinkIsGivenOrCounted_WhenItsAuditRowCannotBeWritten()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");
        await this.ExecAsync("REVOKE INSERT ON audit_log FROM nx_app").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => service.IssueLinksAsync(reader, [a.Public], LibraryLinkIntent.Open)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => service.ListAsync(reader, Filter())).ConfigureAwait(true);

        Assert.Empty(_links.Signed);
    }

    [Fact]
    public async Task ASlowSidecar_IsAnsweredInTime_AsNotReady_WithTheAuditRow()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        _links.Never = true;

        Task<LibraryLinksOutcome> asked = this.Service().IssueLinksAsync(Caller(a, "reader"), [a.Public], LibraryLinkIntent.Open);
        LibraryLinksOutcome outcome = await asked.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, Assert.Single(outcome.Links).Status);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)AuditAction.FileOpened}").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganizationsFile_IsNotFound()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Library b = await this.SeedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await LinkAsync(this.Service(), Caller(b, "owner"), a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
        Assert.Empty(_links.Signed);
    }

    [Theory]
    [InlineData(LibrarySort.Newest)]
    [InlineData(LibrarySort.Biggest)]
    public async Task Paging_OverEqualSizesAndTimesMicrosecondsApart_GivesEveryFileOnce(LibrarySort sort)
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        await this.ExecAsync(
            $"UPDATE storage_object SET created_at = timestamptz '2026-12-01 00:00:00+00' + (('x' || substr(md5(id::text), 1, 2))::bit(8)::int % 3) * interval '300 microseconds' WHERE organization_id = '{a.Id.Value}'").ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");

        List<Guid> seen = [];
        LibraryListFilter filter = Filter() with { Sort = sort, Limit = 1 };
        for (int i = 0; i < 40; i++)
        {
            LibraryListOutcome page = await service.ListAsync(reader, filter).ConfigureAwait(true);
            seen.AddRange(page.Items.Select(static r => r.ObjectId));
            if (!page.HasMore)
            {
                break;
            }

            filter = filter with { AfterObjectId = page.Items[^1].ObjectId, AfterSizeBytes = page.Items[^1].SizeBytes };
        }

        Assert.Equal(12, seen.Count);
        Assert.Equal(12, seen.Distinct().Count());
    }

    [Theory]
    [InlineData(LibrarySort.Newest)]
    [InlineData(LibrarySort.Biggest)]
    public async Task EveryFilter_ReturnsItsOwnFiles(LibrarySort sort)
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        _ = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");

        async Task Expect(LibraryListFilter filter, params Guid[] ids)
        {
            LibraryListOutcome page = await service.ListAsync(reader, filter with { Sort = sort }).ConfigureAwait(true);
            Assert.Equal(ids.Order(), page.Items.Select(static r => r.ObjectId).Order());
        }

        LibraryListFilter all = Filter();
        await Expect(all with { Place = LibraryPlace.Channel }, a.Public, a.Private, a.Forward).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.Direct }, a.Direct).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.Customer }, a.Customer, a.GroupMember).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.Profile }, a.Avatar, a.Sealed).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.StaffRecord }, a.Staff).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.DataExport }, a.Export).ConfigureAwait(true);
        await Expect(all with { Place = LibraryPlace.Unused }, a.NoPlace, a.Unused).ConfigureAwait(true);
        Guid[] byActor = [a.Public, a.Private, a.Direct, a.Forward, a.NoPlace, a.Unused, a.Avatar, a.Sealed];
        await Expect(all with { SenderId = a.Actor }, byActor).ConfigureAwait(true);
        await Expect(all with { RoomId = a.PublicRoom }, a.Public, a.Forward).ConfigureAwait(true);
        await Expect(all with { RoomId = a.PrivateRoom }, a.Private).ConfigureAwait(true);
        await Expect(all with { RoomId = a.PublicRoom, SenderId = a.Actor }, a.Public, a.Forward).ConfigureAwait(true);
        await Expect(all with { RoomId = a.PublicRoom, SenderId = Guid.CreateVersion7() }).ConfigureAwait(true);
        await Expect(all with { MinSizeBytes = 101 }).ConfigureAwait(true);
        await Expect(all with { FromUtc = DateTimeOffset.UtcNow.AddDays(1) }).ConfigureAwait(true);
        await Expect(all with { Kind = LibraryFileKind.Document }).ConfigureAwait(true);

        // A declared type that says something else moves the file to that kind and opens nothing.
        await this.ExecAsync($"UPDATE storage_object SET content_type = 'application/pdf' WHERE id = '{a.Direct}'").ConfigureAwait(true);
        await Expect(all with { Kind = LibraryFileKind.Document }, a.Direct).ConfigureAwait(true);
        LibraryFileRow forged = (await this.RowsAsync(service, reader).ConfigureAwait(true))[a.Direct];
        Assert.Equal((false, string.Empty, string.Empty), (forged.MayOpen, forged.FileName, forged.ContentType));
    }

    [Fact]
    public async Task TheHoursLimit_CountsBothConnectionsOfAMember_AndIsAuditedOnce()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Guid[] many = await this.SeedManyAsync(a).ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext desktop = Caller(a, "reader");
        RequestContext browser = Caller(a, "reader");

        int given = 0;
        int limited = 0;
        for (int i = 0; i < many.Length; i += FileLibraryService.MaxLinks)
        {
            RequestContext context = i % (2 * FileLibraryService.MaxLinks) == 0 ? desktop : browser;
            Guid[] batch = [.. many.Skip(i).Take(FileLibraryService.MaxLinks)];
            LibraryLinksOutcome outcome = await service.IssueLinksAsync(context, batch, LibraryLinkIntent.Tiles).ConfigureAwait(true);
            given += outcome.Links.Count(static l => l.Status == OpStatus.Ok);
            limited += outcome.Links.Count(static l => l.Status == OpStatus.RateLimited);
        }

        Assert.Equal((FileLibraryService.HourLimit, 1), (given, limited));
        Assert.Equal(OpStatus.RateLimited, await LinkAsync(service, browser, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE detail_json ? 'fileLimit'").ConfigureAwait(true));
    }

    [Fact]
    public async Task FilesThatGotNoLink_DoNotUseUpTheHour()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Guid[] many = await this.SeedManyAsync(a).ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");
        _links.Fails = true;
        for (int i = 0; i < FileLibraryService.HourLimit; i += FileLibraryService.MaxLinks)
        {
            Guid[] batch = [.. many.Skip(i).Take(FileLibraryService.MaxLinks)];
            LibraryLinksOutcome outcome = await service.IssueLinksAsync(reader, batch, LibraryLinkIntent.Tiles).ConfigureAwait(true);
            Assert.All(outcome.Links, static l => Assert.Equal(OpStatus.Unavailable, l.Status));
        }

        _links.Fails = false;

        Assert.Equal(OpStatus.Ok, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
    }

    [Fact]
    public async Task AGivenFile_StaysCounted_WhenALaterRequestForItFails()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Guid[] many = await this.SeedManyAsync(a).ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");
        Assert.Equal(OpStatus.Ok, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
        _links.Fails = true;
        Assert.Equal(OpStatus.Unavailable, await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true));
        _links.Fails = false;

        int given = 0;
        for (int i = 0; i < FileLibraryService.HourLimit; i += FileLibraryService.MaxLinks)
        {
            Guid[] batch = [.. many.Skip(i).Take(FileLibraryService.MaxLinks)];
            LibraryLinksOutcome outcome = await service.IssueLinksAsync(reader, batch, LibraryLinkIntent.Tiles).ConfigureAwait(true);
            given += outcome.Links.Count(static l => l.Status == OpStatus.Ok);
        }

        // The first file still takes one place of the hour.
        Assert.Equal(FileLibraryService.HourLimit - 1, given);
    }

    [Fact]
    public async Task TheAuditLog_HidesWhoseFilesAndTheFilterFromAReaderWithoutTheRight()
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext reader = Caller(a, "reader");
        _ = await service.ListAsync(reader, Filter() with { SenderId = a.Actor }).ConfigureAwait(true);
        _ = await LinkAsync(service, reader, a.Public, LibraryLinkIntent.Open).ConfigureAwait(true);
        PostgresAuditLogReader audit = new(_runtime);

        IReadOnlyList<AuditLogListItem> without = await audit
            .ListAuditEntriesAsync(a.Id, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true);
        IReadOnlyList<AuditLogListItem> holding = await audit
            .ListAuditEntriesAsync(a.Id, new AuditLogQuery { Limit = 50, ShowFileLibrary = true }).ConfigureAwait(true);
        IReadOnlyList<AuditLogListItem> byTarget = await audit
            .ListAuditEntriesAsync(a.Id, new AuditLogQuery { Limit = 50, TargetMemberId = new MemberId(a.Actor) }).ConfigureAwait(true);

        Assert.Equal(2, without.Count);
        Assert.All(without, static row =>
        {
            Assert.Null(row.Entry.TargetMemberId);
            Assert.Null(row.Entry.DetailJson);
        });
        Assert.All(holding, static row => Assert.NotNull(row.Entry.DetailJson));
        Assert.Contains(holding, row => row.Entry.TargetMemberId?.Value == a.Actor);
        Assert.Empty(byTarget);
    }

    [Theory]
    [InlineData(LibrarySort.Newest)]
    [InlineData(LibrarySort.Biggest)]
    public async Task ByConversationAndByContact_ItPagesWithoutGapOrRepeat_AndStaysInsideTheOrganization(LibrarySort sort)
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        Library b = await this.SeedAsync().ConfigureAwait(true);
        (Guid one, Guid contact) = await this.DirectConversationOfAsync(a).ConfigureAwait(true);
        Guid second = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
              VALUES ('{a.Id.Value}', '{second}', 2, 'Other page', 1, '{a.Actor}');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind)
              VALUES ('{a.Id.Value}', '{second}', '{second}', '{contact}', 'three', 1, {(int)ChannelConversationKind.Direct});
            """).ConfigureAwait(true);
        Guid[] received =
        [
            await this.CustomerFileAsync(a, one, 2, 1, 10).ConfigureAwait(true),
            await this.CustomerFileAsync(a, one, 3, 1, 30).ConfigureAwait(true),
            await this.CustomerFileAsync(a, one, 4, 1, 30).ConfigureAwait(true),
        ];
        Guid sentByAnAgent = await this.CustomerFileAsync(a, one, 5, 2, 20).ConfigureAwait(true);
        Guid inTheOtherConversation = await this.CustomerFileAsync(a, second, 1, 1, 40).ConfigureAwait(true);
        Guid removed = await this.CustomerFileAsync(a, one, 6, 1, 50).ConfigureAwait(true);
        // The row shows the first message that holds the file, so the other conversation does not list it.
        await this.ExecAsync(
            $"""
            SET session_replication_role = replica;
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, delivery_state, created_at)
              VALUES ('{a.Id.Value}', '{second}', 20, gen_random_uuid(), 1, '{received[0]}', 1, now() + interval '1 minute');
            SET session_replication_role = DEFAULT;
            """).ConfigureAwait(true);
        FileLibraryService service = this.Service();
        RequestContext caller = Caller(a, "reader");
        long before = (await service.GetFiguresAsync(caller).ConfigureAwait(true)).Figures!.Totals.Sum(static t => t.SizeBytes);
        await this.ExecAsync($"UPDATE omni_message SET attachment_removed_at = now() WHERE attachment_object_id = '{removed}'").ConfigureAwait(true);

        LibraryListFilter byConversation = Filter() with { Sort = sort, Limit = 1, ConversationId = one };
        LibraryListFilter byContact = Filter() with { Sort = sort, Limit = 1, SenderContactId = contact };

        Assert.Equal(
            received.Append(sentByAnAgent).Append(a.Customer).Order(),
            (await this.PagesAsync(service, caller, byConversation).ConfigureAwait(true)).Order());
        Assert.Equal(
            received.Append(inTheOtherConversation).Append(a.Customer).Order(),
            (await this.PagesAsync(service, caller, byContact).ConfigureAwait(true)).Order());
        Assert.Equal(
            [inTheOtherConversation],
            await this.PagesAsync(service, caller, byConversation with { ConversationId = second }).ConfigureAwait(true));
        Assert.Empty(await this.PagesAsync(service, Caller(b, "reader"), byConversation).ConfigureAwait(true));
        Assert.Empty(await this.PagesAsync(service, Caller(b, "reader"), byContact).ConfigureAwait(true));
        Assert.DoesNotContain(removed, (await this.RowsAsync(service, caller).ConfigureAwait(true)).Keys);
        Assert.Equal(before - 50, (await this.Service().GetFiguresAsync(caller).ConfigureAwait(true)).Figures!.Totals.Sum(static t => t.SizeBytes));
    }

    [Theory]
    [InlineData("conversation", "room")]
    [InlineData("conversation", "sender")]
    [InlineData("conversation", "contact")]
    [InlineData("contact", "room")]
    [InlineData("contact", "sender")]
    public async Task TheConversationAndContactFiltersStandAlone(string one, string other)
    {
        Library a = await this.SeedAsync().ConfigureAwait(true);
        LibraryListFilter filter = With(With(Filter(), one, a), other, a);

        LibraryListOutcome outcome = await this.Service().ListAsync(Caller(a, "reader"), filter).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true));

        static LibraryListFilter With(LibraryListFilter filter, string which, Library library)
            => which switch
            {
                "room" => filter with { RoomId = library.PublicRoom },
                "sender" => filter with { SenderId = library.Actor },
                "contact" => filter with { SenderContactId = Guid.CreateVersion7() },
                _ => filter with { ConversationId = library.GroupConversation },
            };
    }

    private async Task<List<Guid>> PagesAsync(FileLibraryService service, RequestContext caller, LibraryListFilter filter)
    {
        List<Guid> seen = [];
        while (true)
        {
            LibraryListOutcome page = await service.ListAsync(caller, filter).ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, page.Status);
            if (page.Items.Count == 0)
            {
                return seen;
            }

            Assert.DoesNotContain(page.Items[^1].ObjectId, seen);
            seen.AddRange(page.Items.Select(static r => r.ObjectId));
            filter = filter with { AfterObjectId = page.Items[^1].ObjectId, AfterSizeBytes = page.Items[^1].SizeBytes };
            if (!page.HasMore)
            {
                return seen;
            }
        }
    }

    private async Task<(Guid Conversation, Guid Contact)> DirectConversationOfAsync(Library a)
    {
        string where = $"FROM omni_conversation WHERE organization_id = '{a.Id.Value}' AND provider_thread_id = 'one'";
        return (await this.ScalarAsync<Guid>($"SELECT id {where}").ConfigureAwait(false),
            await this.ScalarAsync<Guid>($"SELECT contact_id {where}").ConfigureAwait(false));
    }

    private async Task<Guid> CustomerFileAsync(Library a, Guid conversation, int seq, int direction, int size)
    {
        Guid file = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            SET session_replication_role = replica;
            INSERT INTO storage_object (organization_id, id, purpose, object_key, original_file_name, content_type, size_bytes, status)
              VALUES ('{a.Id.Value}', '{file}', {(int)StorageObjectPurpose.OmniMedia}, '{file:N}', 'invented.png', 'image/png', {size}, 2);
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state)
              VALUES ('{a.Id.Value}', '{conversation}', {seq + 1}, gen_random_uuid(), {direction}, '{file}', 'invented.png', 'image/png', {size}, 1);
            SET session_replication_role = DEFAULT;
            """).ConfigureAwait(false);
        return file;
    }

    private static LibraryListFilter Filter() => new() { Sort = LibrarySort.Newest, Limit = 100 };

    private static async Task<OpStatus> LinkAsync(FileLibraryService service, RequestContext context, Guid id, LibraryLinkIntent intent)
        => Assert.Single((await service.IssueLinksAsync(context, [id], intent).ConfigureAwait(false)).Links).Status;

    private static RequestContext Caller(Library library, string who)
    {
        IReadOnlyList<OrganizationRoleDefinition> system = SystemRoleCatalog.CreateSystemRoles(library.Id, DateTimeOffset.UnixEpoch);
        List<OrganizationRoleDefinition> held = [];
        foreach (string part in who.Split('+'))
        {
            string[] nodes = part switch
            {
                "reader" => [Permissions.ComplianceFileRead],
                "delete" => [Permissions.ComplianceFileDelete],
                "rooms" => [Permissions.ChatRoomAdminister],
                _ => [],
            };
            held.Add(nodes.Length == 0
                ? system.Single(r => r.Slug.Equals(part, StringComparison.OrdinalIgnoreCase))
                : new OrganizationRoleDefinition
                {
                    Id = RoleId.NewVersion7(),
                    OrganizationId = library.Id,
                    Slug = part,
                    DisplayName = part,
                    Priority = 100,
                    AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                    Permissions = [.. nodes],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                });
        }

        return new RequestContext(
            library.Id,
            new MemberId(library.Actor),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            default,
            EffectivePermissionSet.FromDefinitions(held),
            0,
            1,
            CancellationToken.None);
    }

    private FileLibraryService Service()
        => new(new PostgresFileLibraryStore(_runtime), _links, TimeProvider.System);

    private async Task<Dictionary<Guid, LibraryFileRow>> RowsAsync(FileLibraryService service, RequestContext context)
    {
        LibraryListOutcome page = await service.ListAsync(context, Filter()).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, page.Status);
        return page.Items.ToDictionary(static r => r.ObjectId);
    }

    // One file more than the hour's limit, all of them openable.
    private async Task<Guid[]> SeedManyAsync(Library a)
    {
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status)
            SELECT '{a.Id.Value}', md5('{a.Id.Value}' || n)::uuid, '{a.Actor}', {(int)StorageObjectPurpose.UserAvatar}, 'many/' || n, 'x', 'image/png', 1, 2
            FROM generate_series(1, {FileLibraryService.HourLimit + 1}) AS n;
            UPDATE storage_object SET purpose = {(int)StorageObjectPurpose.OmniMedia} WHERE organization_id = '{a.Id.Value}' AND object_key LIKE 'many/%';
            INSERT INTO omni_quick_reply (organization_id, id, scope, shortcut, title, body, attachment_object_ids)
            SELECT '{a.Id.Value}', gen_random_uuid(), 1, 'many', 'many', 'many', array_agg(id)
            FROM storage_object WHERE organization_id = '{a.Id.Value}' AND object_key LIKE 'many/%';
            """).ConfigureAwait(false);
        return await this.IdsAsync($"SELECT id FROM storage_object WHERE organization_id = '{a.Id.Value}' AND object_key LIKE 'many/%'").ConfigureAwait(false);
    }

    // One file of each kind of row, and rows that must be absent.
    private async Task<Library> SeedAsync()
    {
        Library l = new(OrganizationId.NewVersion7());
        Guid o = l.Id.Value;
        Guid direct = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        Guid groupContact = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        StringBuilder sql = new();
        _ = sql.Append(CultureInfo.InvariantCulture, $"""
            SET session_replication_role = replica;
            INSERT INTO organization (id, slug, name, status) VALUES ('{o}', 'o-{o:N}', 'Organization', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{o}', '{l.Actor}', 'Actor', 1, 1);
            INSERT INTO room (organization_id, id, kind, created_by, name) VALUES
              ('{o}', '{l.PublicRoom}', {(int)RoomKind.PublicChannel}, '{l.Actor}', 'public-channel'),
              ('{o}', '{l.PrivateRoom}', {(int)RoomKind.PrivateChannel}, '{l.Actor}', 'private-channel');
            INSERT INTO room (organization_id, id, kind, created_by, dm_low, dm_high)
              VALUES ('{o}', '{direct}', {(int)RoomKind.Direct}, '{l.Actor}', LEAST('{l.Actor}'::uuid, '{contact}'::uuid), GREATEST('{l.Actor}'::uuid, '{contact}'::uuid));
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
              VALUES ('{o}', '{account}', 1, 'Page', 1, '{l.Actor}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{o}', '{contact}', '{Phone}'), ('{o}', '{groupContact}', 'Group');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES
              ('{o}', '{conversation}', '{account}', '{contact}', 'one', 1, {(int)ChannelConversationKind.Direct}),
              ('{o}', '{l.GroupConversation}', '{account}', '{groupContact}', 'two', 1, {(int)ChannelConversationKind.Group});
            """);
        int seq = 0;

        void File(Guid id, StorageObjectPurpose purpose, string name, Guid? room = null, string? key = null, int status = 2)
            => _ = sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, image_width, image_height, status)
                VALUES ('{o}', '{id}', '{l.Actor}', {(room is null ? "NULL" : $"'{room}'")}, {(int)purpose}, '{key ?? $"{o:N}/{id:N}"}', '{name}', 'image/png', 100, 8, 6, {status});
                """);

        void Message(Guid file, Guid room, string name, string extra = "NULL")
        {
            seq++;
            _ = sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, recalled_at)
                VALUES ('{o}', gen_random_uuid(), '{room}', {seq}, {seq}, '{l.Actor}', 0, 'words', '{file}', '{name}', 'image/png', 100, {extra});
                """);
        }

        void Chat(Guid id, Guid room, string name, string? key = null, string recalled = "NULL")
        {
            File(id, StorageObjectPurpose.ChatAttachment, name, room, key);
            Message(id, room, name, recalled);
        }

        Chat(l.Public, l.PublicRoom, "public-file");
        Chat(l.Private, l.PrivateRoom, Secret);
        Chat(l.Direct, direct, Secret, key: $"{o:N}/forwarded");
        Chat(l.Forward, l.PublicRoom, "forwarded", key: $"{o:N}/forwarded");
        File(l.NoPlace, StorageObjectPurpose.ChatAttachment, Secret);
        File(l.Unused, StorageObjectPurpose.OmniMedia, "unused");
        File(l.Customer, StorageObjectPurpose.OmniMedia, "customer-file");
        File(l.GroupMember, StorageObjectPurpose.OmniMedia, "group-file");
        File(l.Avatar, StorageObjectPurpose.UserAvatar, "avatar");
        File(l.Export, StorageObjectPurpose.DataExport, Secret);
        File(l.Staff, StorageObjectPurpose.StaffRecordFile, Secret);
        // A picture of a private channel.
        File(l.Sealed, StorageObjectPurpose.RoomAvatar, Secret);

        // Not listed: recalled, cleared for everyone, never committed.
        Chat(Guid.CreateVersion7(), l.PublicRoom, "recalled", recalled: "now()");
        File(Guid.CreateVersion7(), StorageObjectPurpose.ChatAttachment, "pending", l.PublicRoom, status: 1);
        Guid clearedRoom = Guid.CreateVersion7();
        _ = sql.Append(CultureInfo.InvariantCulture, $"""
            INSERT INTO room (organization_id, id, kind, created_by, name, cleared_for_all_seq)
              VALUES ('{o}', '{clearedRoom}', {(int)RoomKind.PublicChannel}, '{l.Actor}', 'cleared', 1000);
            """);
        Chat(Guid.CreateVersion7(), clearedRoom, "cleared");

        _ = sql.Append(CultureInfo.InvariantCulture, $"""
            UPDATE member SET avatar_object_id = '{l.Avatar}' WHERE organization_id = '{o}' AND id = '{l.Actor}';
            UPDATE room SET avatar_object_id = '{l.Sealed}' WHERE id = '{l.PrivateRoom}';
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state)
              VALUES ('{o}', '{conversation}', 1, gen_random_uuid(), 1, '{l.Customer}', 'customer-file', 'image/png', 100, 1);
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state, sender_provider_user_id, sender_display_name)
              VALUES ('{o}', '{l.GroupConversation}', 1, gen_random_uuid(), 1, '{l.GroupMember}', 'group-file', 'image/png', 100, 1, 'provider-1', 'Group Person');
            -- The copy is stored after the message of the 1-1 room, so the figures count the bytes there.
            UPDATE storage_object SET created_at = now() + interval '1 second' WHERE id = '{l.Forward}';
            -- Media a customer sent has no uploader.
            UPDATE storage_object SET uploader_id = NULL WHERE id IN ('{l.Customer}', '{l.GroupMember}');
            SET session_replication_role = DEFAULT;
            """);
        await this.ExecAsync(sql.ToString()).ConfigureAwait(false);
        return l;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<Guid[]> IdsAsync(string sql)
    {
        List<Guid> ids = [];
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        return [.. ids];
    }

    private sealed class Library
    {
        public Library(OrganizationId id) => this.Id = id;

        public OrganizationId Id { get; }

        public Guid Actor { get; } = Guid.CreateVersion7();

        public Guid PublicRoom { get; } = Guid.CreateVersion7();

        public Guid PrivateRoom { get; } = Guid.CreateVersion7();

        public Guid GroupConversation { get; } = Guid.CreateVersion7();

        public Guid Public { get; } = Guid.CreateVersion7();

        public Guid Private { get; } = Guid.CreateVersion7();

        public Guid Direct { get; } = Guid.CreateVersion7();

        public Guid Forward { get; } = Guid.CreateVersion7();

        public Guid NoPlace { get; } = Guid.CreateVersion7();

        public Guid Unused { get; } = Guid.CreateVersion7();

        public Guid Customer { get; } = Guid.CreateVersion7();

        public Guid GroupMember { get; } = Guid.CreateVersion7();

        public Guid Avatar { get; } = Guid.CreateVersion7();

        public Guid Export { get; } = Guid.CreateVersion7();

        public Guid Staff { get; } = Guid.CreateVersion7();

        public Guid Sealed { get; } = Guid.CreateVersion7();
    }

    private sealed class RecordingLinks : IStorageLinkIssuer
    {
        public List<string> Signed { get; } = [];

        public bool Never { get; set; }

        public bool Fails { get; set; }

        public async Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct)
        {
            if (this.Never)
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            if (this.Fails)
            {
                return null;
            }

            lock (this.Signed)
            {
                this.Signed.Add(ticket.ObjectKey);
            }

            return new StorageLink("https://storage.invalid/" + ticket.ObjectId.Value.ToString("N"), new Dictionary<string, string>());
        }
    }
}
