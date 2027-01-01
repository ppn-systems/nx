// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

public sealed class CustomerExportTests
{
    private readonly ICustomerBookSocketClient _client = Substitute.For<ICustomerBookSocketClient>();
    private readonly List<(Guid Id, CustomerBookFilter Filter)> _asked = [];
    private readonly HashSet<string> _permissions = [AdminPermissions.ExportMember, AdminPermissions.ConversationAssign];
    private readonly List<string> _saved = [];
    private static readonly Guid s_export = Guid.CreateVersion7();

    private Func<CancellationToken, Task> _wait = static _ => Task.CompletedTask;
    private int _waits;

    private Func<int, Task<CustomerExportPage>> _page = static n => Task.FromResult(Page(n == 1, "c" + n));

    public CustomerExportTests()
        => _ = _client.ExportAsync(Arg.Any<Guid>(), Arg.Any<CustomerBookFilter>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _asked.Add((call.ArgAt<Guid>(0), call.ArgAt<CustomerBookFilter>(1)));
                // As the server does: an empty id starts an export, and only its own id gets a later page.
                // A refused packet leaves the server where it was, so the same id comes again.
                return call.ArgAt<Guid>(0) == Guid.Empty || call.ArgAt<Guid>(0) == s_export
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
    public async Task APageRefusedForComingTooFast_IsAskedAgainAfterAWait()
    {
        _page = n => n is 1 or 3
            ? Task.FromException<CustomerExportPage>(TooFast())
            : Task.FromResult(Page(n == 2, "c" + n));
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());

        Assert.True(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));

        Assert.Equal([Guid.Empty, Guid.Empty, s_export, s_export], _asked.Select(static a => a.Id));
        Assert.Equal(2, _waits);
        Assert.Equal(["c2", "c4"], _saved);
    }

    [Fact]
    public async Task TheBoundIsForOnePage_NotForTheWholeFile()
    {
        // Every one of 12 pages is refused once: more waits in all than one page may have.
        _page = static n => n % 2 == 1
            ? Task.FromException<CustomerExportPage>(TooFast())
            : Task.FromResult(Page(n < 24, "c" + n));
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());

        Assert.True(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));

        Assert.Equal((12, 12), (_waits, _saved.Count));
    }

    [Fact]
    public async Task ALimitThatNeverEnds_GivesTheError()
    {
        _page = static _ => Task.FromException<CustomerExportPage>(TooFast());

        CustomerExport export = await this.RunAsync().ConfigureAwait(true);

        Assert.Equal(("Error_RateLimited", 10, 11), (export.ErrorKey, _waits, _asked.Count));
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavingOrLosingARightDuringTheWait_AsksNoMore(bool leaves)
    {
        _page = static _ => Task.FromException<CustomerExportPage>(TooFast());
        TaskCompletionSource waiting = new();
        CancellationToken waited = default;
        _wait = ct =>
        {
            waited = ct;
            return waiting.Task;
        };
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());
        Task<bool> run = export.ConfirmAsync(this.SaveAsync);

        if (leaves)
        {
            export.Abort();
            Assert.True(waited.IsCancellationRequested);
        }
        else
        {
            _ = _permissions.Remove(AdminPermissions.ExportMember);
        }

        waiting.SetResult();

        Assert.False(await run.ConfigureAwait(true));
        _ = Assert.Single(_asked);
        Assert.Equal(CustomerExportPhase.Closed, export.Phase);
    }

    private static RequestRejectedException TooFast()
        => new(ProtocolReason.RATE_LIMITED, ProtocolAdvice.NONE, 0x40FC, 1, TimeSpan.Zero, 0);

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

    private CustomerExport NewExport() => new(() => _client, _permissions.Contains, this.DelayAsync);

    private Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), delay);
        _waits++;
        return _wait(ct);
    }

    private async Task<CustomerExport> RunAsync()
    {
        CustomerExport export = this.NewExport();
        export.Ask(new CustomerBookFilter());
        Assert.False(await export.ConfirmAsync(this.SaveAsync).ConfigureAwait(true));
        return export;
    }
}
