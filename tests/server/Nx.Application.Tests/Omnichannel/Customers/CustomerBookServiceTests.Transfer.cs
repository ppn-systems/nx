// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Omnichannel.Customers;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Customers;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

public sealed partial class CustomerBookServiceTests
{
    [Fact]
    public async Task AnImport_NeedsTheAssignNode_AndAnActiveCaller()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext others = Context(s_member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.ComplianceExport);

        CustomerImportResult refused = await _service.ImportAsync(others, [Line("A")]).ConfigureAwait(true);
        CustomerImportResult disabled = await _service.ImportAsync(Context(s_disabled, Permissions.OmnichannelConversationAssign), [Line("A")]).ConfigureAwait(true);

        Assert.Equal((OpStatus.Forbidden, 0), (refused.Status, refused.Outcomes.Count));
        Assert.Equal(OpStatus.Unauthorized, disabled.Status);
        Assert.Empty(_store.Imports);
    }

    [Fact]
    public async Task EachLine_IsAnsweredInItsPlace_ByTheRulesOfACustomerAddedByHand()
    {
        await this.SeedAsync().ConfigureAwait(true);
        Guid twice = Guid.CreateVersion7();
        CustomerImportLine good = Line("  Khách ", "+84 901 234 567") with { Id = twice };
        CustomerImportLine[] lines =
        [
            Line(" "),
            good,
            Line("Số sai", "12345"),
            Line("Cùng mã") with { Id = twice },
            Line("Không mã") with { Id = Guid.Empty },
            Line("Ngày sai") with { Details = new CustomerDetailsInput(31, 2, 0, string.Empty, MemberGender.Unspecified) },
            Line("Trùng số", "0902222222"),
        ];
        _store.Imported = [CustomerImportOutcome.Added, CustomerImportOutcome.NumberInUse];

        CustomerImportResult result = await _service.ImportAsync(Context(s_member, Permissions.OmnichannelConversationAssign), lines).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(
            [
                CustomerImportOutcome.Invalid, CustomerImportOutcome.Added, CustomerImportOutcome.Invalid, CustomerImportOutcome.Invalid,
                CustomerImportOutcome.Invalid, CustomerImportOutcome.Invalid, CustomerImportOutcome.NumberInUse,
            ],
            result.Outcomes);
        IReadOnlyList<NewCustomer> written = Assert.Single(_store.Imports);
        Assert.Equal(2, written.Count);
        Assert.Equal((twice, "Khách", "0901234567", s_member.Value), (written[0].ContactId, written[0].DisplayName, written[0].Phone, written[0].CreatedBy));
    }

    [Fact]
    public async Task ThePacketsAuditEntry_HoldsTheNumberAddedAndNothingElse()
    {
        await this.SeedAsync().ConfigureAwait(true);

        _ = await _service
            .ImportAsync(Context(s_member, Permissions.OmnichannelConversationAssign), [Line("Sentinel Tên", "0901234567"), Line("B")])
            .ConfigureAwait(true);

        AuditLogEntry entry = Assert.Single(_store.ImportAudits);
        Assert.Equal((AuditAction.CustomersImported, s_member, s_organization), (entry.Action, entry.ActorMemberId!.Value, entry.OrganizationId));
        Assert.Equal("""{"count":2}""", entry.DetailJson);
    }

    [Theory]
    [InlineData(Permissions.ComplianceExport, null)]
    [InlineData(null, Permissions.OmnichannelConversationAssign)]
    public async Task AnExport_NeedsBothNodes(string? first, string? second)
    {
        await this.SeedAsync().ConfigureAwait(true);
        string[] held = [.. new[] { first, second }.OfType<string>()];

        CustomerExportResult result = await _service.ExportAsync(Context(s_member, held), Guid.Empty, Request()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(_store.Counts);
        Assert.Empty(_store.Lists);
        Assert.Empty(this.Exports());
    }

    [Fact]
    public async Task AnExport_CountsToTheLimit_AndAsksToFilterWhenMoreMatch()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Count = new CustomerBookCount(10_000, true);

        CustomerExportResult result = await _service.ExportAsync(Exporter(), Guid.Empty, Request()).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, true, 0, Guid.Empty), (result.Status, result.TooMany, result.Customers!.Count, result.ExportId));
        Assert.Equal(10_000, Assert.Single(_store.Caps));
        Assert.Empty(_store.Lists);
        Assert.Empty(this.Exports());
    }

    [Fact]
    public async Task TheAuditEntry_IsWrittenBeforeAnyRowIsRead_WithKindsOfFilterOnly()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Count = new CustomerBookCount(3, false);
        _store.Page = Page(1, more: false);
        _store.OnList = () => Assert.Single(this.Exports());
        CustomerBookRequest asked = Request() with
        {
            Text = "0909123123",
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            Unassigned = true,
            Phone = InboxPhoneFilter.WithPhone,
            ChannelAccountIds = [Guid.CreateVersion7()],
            Bought = CustomerBoughtFilter.Bought,
            AddedFromUnixMs = 1_000,
        };

        CustomerExportResult result = await _service.ExportAsync(Exporter(), Guid.Empty, asked).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 3), (result.Status, result.Total));
        AuditLogEntry entry = Assert.Single(this.Exports());
        Assert.Equal((s_member, s_organization, _time.GetUtcNow()), (entry.ActorMemberId!.Value, entry.OrganizationId, entry.CreatedAt));
        Assert.Equal(
            """{"count":3,"filters":["text","stage","tags","unassigned","phone","channelAccounts","bought","added"]}""",
            entry.DetailJson);
    }

    [Fact]
    public async Task WhenTheAuditEntryCannotBeWritten_NoNumberLeaves()
    {
        await this.SeedAsync().ConfigureAwait(true);
        CustomerBookService service = new(_store, _inbox, _identity, new NoAudit(), _time);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportAsync(Exporter(), Guid.Empty, Request())).ConfigureAwait(true);

        Assert.Empty(_store.Lists);
    }

    [Fact]
    public async Task LaterPages_KeepTheFiltersAndThePlace_AndAreNotAuditedAgain()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Count = new CustomerBookCount(150, false);
        _store.Page = Page(100, more: true);
        Guid last = _store.Page.Customers[^1].ContactId;
        _store.Phones[last] = "0901234567";
        CustomerExportResult first = await _service.ExportAsync(Exporter(), Guid.Empty, Request() with { Text = "an" }).ConfigureAwait(true);
        _store.Page = Page(50, more: false);

        CustomerExportResult second = await _service.ExportAsync(Exporter(), first.ExportId, Request() with { Text = "khac" }).ConfigureAwait(true);
        CustomerExportResult after = await _service.ExportAsync(Exporter(), first.ExportId, Request()).ConfigureAwait(true);

        Assert.Equal((true, 150, "0901234567"), (first.HasMore, first.Total, first.Customers![^1].PhoneNumber));
        Assert.Equal((OpStatus.Ok, false, 50), (second.Status, second.HasMore, second.Customers!.Count));
        Assert.Equal(OpStatus.NotFound, after.Status);
        Assert.Equal(2, _store.Lists.Count);
        Assert.Equal((100, "an", new CustomerBookCursor(last, 7, "n")), (_store.Lists[1].Limit, _store.Lists[1].Query.Text, _store.Lists[1].After));
        Assert.True(_store.Lists[1].Scope.SeesEveryContact);
        _ = Assert.Single(this.Exports());
    }

    [Fact]
    public async Task AnotherMember_AnotherId_AndALostRight_CannotGoOn()
    {
        await this.SeedAsync().ConfigureAwait(true);
        MemberId other = MemberId.NewVersion7();
        await this.SeedMemberAsync(other, MemberStatus.Active).ConfigureAwait(true);
        _store.Page = Page(100, more: true);
        CustomerExportResult first = await _service.ExportAsync(Exporter(), Guid.Empty, Request()).ConfigureAwait(true);

        CustomerExportResult theirs = await _service
            .ExportAsync(Context(other, Permissions.ComplianceExport, Permissions.OmnichannelConversationAssign), first.ExportId, Request())
            .ConfigureAwait(true);
        CustomerExportResult wrong = await _service.ExportAsync(Exporter(), Guid.CreateVersion7(), Request()).ConfigureAwait(true);
        CustomerExportResult lost = await _service
            .ExportAsync(Context(s_member, Permissions.OmnichannelConversationAssign), first.ExportId, Request())
            .ConfigureAwait(true);

        Assert.Equal((OpStatus.NotFound, OpStatus.NotFound, OpStatus.Forbidden), (theirs.Status, wrong.Status, lost.Status));
        _ = Assert.Single(_store.Lists);
    }

    [Fact]
    public async Task AnExportLeftIdle_IsGone_AndAPageReadKeepsItAlive()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Page = Page(100, more: true);
        CustomerExportResult first = await _service.ExportAsync(Exporter(), Guid.Empty, Request()).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(OpStatus.Ok, (await _service.ExportAsync(Exporter(), first.ExportId, Request()).ConfigureAwait(true)).Status);
        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(OpStatus.Ok, (await _service.ExportAsync(Exporter(), first.ExportId, Request()).ConfigureAwait(true)).Status);
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(OpStatus.NotFound, (await _service.ExportAsync(Exporter(), first.ExportId, Request()).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task NoExport_ReadsMoreThanTheMostOneHolds()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Count = new CustomerBookCount(10_000, false);
        _store.Page = Page(100, more: true);
        CustomerExportResult page = await _service.ExportAsync(Exporter(), Guid.Empty, Request()).ConfigureAwait(true);
        int read = page.Customers!.Count;
        while (page.HasMore)
        {
            page = await _service.ExportAsync(Exporter(), page.ExportId, Request()).ConfigureAwait(true);
            read += page.Customers!.Count;
        }

        Assert.Equal((10_000, 100), (read, _store.Lists.Count));
    }

    [Fact]
    public async Task MatchesThatGrowPastTheMost_AreReadOnlyUpToIt()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Count = new CustomerBookCount(10_000, false);
        _store.Page = Page(50, more: true);
        CustomerExportResult page = await _service.ExportAsync(Exporter(), Guid.Empty, Request()).ConfigureAwait(true);
        _store.Page = Page(100, more: true);
        while (page.HasMore)
        {
            page = await _service.ExportAsync(Exporter(), page.ExportId, Request()).ConfigureAwait(true);
        }

        // 50 and 99 times 100 are read: the last ask is for what is left.
        Assert.Equal(50, _store.Lists[^1].Limit);
    }

    private static RequestContext Exporter() => Context(s_member, Permissions.ComplianceExport, Permissions.OmnichannelConversationAssign);

    private static CustomerImportLine Line(string name, string phone = "") => new(Guid.CreateVersion7(), name, phone, Input());

    private static CustomerBookPage Page(int rows, bool more)
        => new(
            [.. Enumerable.Range(0, rows).Select(static _ => new CustomerBookRow { ContactId = Guid.CreateVersion7(), DisplayName = "K" })],
            more,
            7,
            "n");

    private IEnumerable<AuditLogEntry> Exports()
        => _identity.AuditEntriesSnapshot().Where(static e => e.Action == AuditAction.CustomerListExported);

    private sealed class NoAudit : IIdentityAuditWriter
    {
        public Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
            => throw new InvalidOperationException("no audit");
    }
}
