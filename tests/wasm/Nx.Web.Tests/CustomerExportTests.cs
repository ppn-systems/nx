// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class CustomerExportTests
{
    private readonly ICustomerBookClient _client = Substitute.For<ICustomerBookClient>();
    private readonly List<(Guid Id, CustomerBookFilter Filter)> _asked = [];
    private readonly HashSet<string> _permissions = [AdminPermissions.ExportMember, AdminPermissions.ConversationAssign];
    private readonly List<string> _saved = [];
    private static readonly Guid s_export = Guid.CreateVersion7();

    private Func<int, Task<CustomerExportPage>> _page = static n => Task.FromResult(Page(n == 1, "c" + n));

    public CustomerExportTests()
        => _ = _client.ExportAsync(Arg.Any<Guid>(), Arg.Any<CustomerBookFilter>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _asked.Add((call.ArgAt<Guid>(0), call.ArgAt<CustomerBookFilter>(1)));
                // As the server does: an empty id starts an export, and only its own id gets a later page.
                return call.ArgAt<Guid>(0) == (_asked.Count == 1 ? Guid.Empty : s_export)
                    ? _page(_asked.Count)
                    : Task.FromResult(new CustomerExportPage(OpStatus.NotFound, Guid.Empty, [], false, 0, false));
            });

    [Fact]
    public async Task Ask_ReadsNothingUntilTheMemberAgrees()
    {
        CustomerExport export = this.NewExport();

        export.Ask(new CustomerBookFilter("an"));

        Assert.Equal(CustomerExportPhase.Confirm, export.Phase);
        Assert.Empty(_asked);
        export.Abort();
        Assert.False(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));
        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData(AdminPermissions.ExportMember)]
    [InlineData(AdminPermissions.ConversationAssign)]
    public void Ask_NeedsBothRights(string missing)
    {
        _ = _permissions.Remove(missing);
        CustomerExport export = this.NewExport();

        export.Ask(new CustomerBookFilter());

        Assert.Equal(CustomerExportPhase.Closed, export.Phase);
    }

    [Fact]
    public async Task Confirm_ReadsEveryPageUnderOneId_WithTheSearchAsked_AndSavesInOrder()
    {
        CustomerExport export = this.NewExport();
        CustomerBookFilter filter = new("an");
        export.Ask(filter);

        Assert.True(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));

        Assert.Equal(["c1", "c2"], _saved);
        Assert.Equal(2, _asked.Count);
        Assert.Equal([Guid.Empty, s_export], _asked.Select(static a => a.Id));
        Assert.All(_asked, a => Assert.Equal(filter, a.Filter));
        Assert.Equal(CustomerExportPhase.Closed, export.Phase);
    }

    [Fact]
    public async Task ACustomerOnTwoPages_IsWrittenOnce_AndTheTotalIsSaidWhileReading()
    {
        CustomerExportPage first = Page(true, "c1");
        TaskCompletionSource<CustomerExportPage> held = new();
        _page = n => n == 1 ? Task.FromResult(first) : held.Task;
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());
        int said = 0;
        export.Changed += () => said = export.Total;

        Task<bool> run = export.ConfirmAsync(this.SaveAsync);

        Assert.Equal((2, 2), (export.Total, said));
        held.SetResult(first with { HasMore = false });
        Assert.True(await run.ConfigureAwait(true));
        Assert.Equal(["c1"], _saved);
        Assert.Equal(0, export.Total);
    }

    [Fact]
    public async Task TooMany_SavesNothing_AndAsksToFilter()
    {
        _page = static _ => Task.FromResult(new CustomerExportPage(OpStatus.Ok, Guid.Empty, [], false, 10_001, true));

        CustomerExport export = await this.RunAsync().ConfigureAwait(true);

        Assert.Equal(("Book_Export_TooMany", CustomerExportPhase.Confirm), (export.ErrorKey, export.Phase));
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedPage_SavesNoHalfFile(bool refused)
    {
        _page = n => n == 1
            ? Task.FromResult(Page(true, "c1"))
            : refused
                ? Task.FromResult(new CustomerExportPage(OpStatus.NotFound, Guid.Empty, [], false, 0, false))
                : Task.FromException<CustomerExportPage>(new TimeoutException());

        CustomerExport export = await this.RunAsync().ConfigureAwait(true);

        Assert.Equal(refused ? "Error_NotFound" : ScreenErrors.Network, export.ErrorKey);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task LosingARight_StopsTheReading_AndSavesNothing()
    {
        _page = n =>
        {
            _ = _permissions.Remove(AdminPermissions.ExportMember);
            return Task.FromResult(Page(n < 3, "c" + n));
        };

        CustomerExport export = await this.RunAsync().ConfigureAwait(true);

        _ = Assert.Single(_asked);
        Assert.Empty(_saved);
        Assert.Equal(CustomerExportPhase.Closed, export.Phase);
    }

    [Fact]
    public async Task LeavingThePage_StopsTheReading_AndSavesNothing()
    {
        TaskCompletionSource<CustomerExportPage> held = new();
        _page = _ => held.Task;
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());
        Task<bool> run = export.ConfirmAsync(this.SaveAsync);

        export.Abort();
        held.SetResult(Page(false, "c1"));

        Assert.False(await run.ConfigureAwait(true));
        Assert.Empty(_saved);
        Assert.Equal(CustomerExportPhase.Closed, export.Phase);
    }

    [Fact]
    public void Rows_WriteTheNamesAndTheDays_WithTheNumberInFull_AndNoAmount()
    {
        Guid stage = Guid.NewGuid();
        Guid tag = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        long day = new DateTimeOffset(2026, 3, 5, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        CustomerExportEntry entry = new(
            Guid.NewGuid(), "An", "0900000001", [ChannelKind.ZaloPersonal, ChannelKind.ZaloPersonal], stage, [tag, Guid.NewGuid()],
            [member], 2, day, 0, day);
        CustomerExportNames names = new(
            id => id == stage ? "Step" : null, id => id == tag ? "Tag" : null, id => id == member ? "Member" : "?", static _ => "Zalo");
        FakeTimeProvider time = new();

        IReadOnlyList<IReadOnlyList<string>> rows = CustomerExport.Rows(["h"], [entry], names, time);

        Assert.Equal(["h"], rows[0]);
        Assert.Equal(["An", "0900 000 001", "Zalo", "Step", "Tag", "Member", "2", "05/03/2026", "", "05/03/2026"], rows[1]);
    }

    private static CustomerExportPage Page(bool more, string name)
        => new(
            OpStatus.Ok,
            s_export,
            [new CustomerExportEntry(Guid.NewGuid(), name, "", [], Guid.Empty, [], [], 0, 0, 0, 0)],
            more,
            2,
            false);

    private Task SaveAsync(IReadOnlyList<CustomerExportEntry> entries, CancellationToken ct)
    {
        _saved.AddRange(entries.Select(static e => e.DisplayName));
        return Task.CompletedTask;
    }

    private CustomerExport NewExport() => new(() => _client, _permissions.Contains);

    private async Task<CustomerExport> RunAsync()
    {
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());
        Assert.False(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));
        return export;
    }
}
