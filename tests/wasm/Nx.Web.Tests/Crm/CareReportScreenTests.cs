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
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm.Reports;
using Xunit;

namespace Nx.Web.Tests.Crm;

public sealed class CareReportScreenTests
{
    private static readonly Guid s_an = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid s_binh = Guid.Parse("01930000-0000-7000-8000-000000000002");

    // 2026-12-18 00:00 at +07:00.
    private static readonly DateTimeOffset s_midnight = new(2026, 12, 17, 17, 0, 0, TimeSpan.Zero);

    private sealed class Fixture
    {
        public ICareReportSocketClient Reports { get; } = Substitute.For<ICareReportSocketClient>();

        public IChannelAccountSocketClient Accounts { get; } = Substitute.For<IChannelAccountSocketClient>();

        public FakeTimeProvider Time { get; } = new(s_midnight.AddHours(10));

        public List<(long From, long To, int Offset, Guid Account)> Asked { get; } = [];

        public OpStatus Status { get; set; } = OpStatus.Ok;

        public CareReportScreen Screen { get; }

        public Fixture()
        {
            this.Time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("vn", TimeSpan.FromHours(7), "vn", "vn"));
            _ = this.Accounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], false)));
            _ = this.Reports.GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    this.Asked.Add((call.ArgAt<long>(0), call.ArgAt<long>(1), call.ArgAt<int>(2), call.ArgAt<Guid>(3)));
                    return Task.FromResult(new CareReportOutcome(this.Status, this.Status == OpStatus.Ok ? Sample() : null));
                });
            this.Screen = new CareReportScreen(() => this.Reports, () => this.Accounts, this.Time);
        }

        private static CareReportSnapshot Sample()
        {
            CareFiguresSnapshot figures = new(1, 2, 3, 4, 90_000, 7_200_000, 1, 2, 3);
            return new CareReportSnapshot(
                5,
                2,
                1,
                s_midnight.AddHours(9).ToUnixTimeMilliseconds(),
                figures,
                [new CareDaySnapshot(s_midnight.ToUnixTimeMilliseconds(), figures)],
                [
                    new CareMemberSnapshot(s_an, "=An", false, 1, 9, 2_000, 0),
                    new CareMemberSnapshot(s_binh, string.Empty, true, 7, 1, 61_000, 3),
                ],
                false);
        }
    }

    [Theory]
    [InlineData(CarePeriodChoice.Today, 0)]
    [InlineData(CarePeriodChoice.Week, -6)]
    [InlineData(CarePeriodChoice.Month, -29)]
    [InlineData(CarePeriodChoice.Quarter, -89)]
    public async Task APeriod_IsAskedFromMidnightToMidnightOfTheViewersZone(CarePeriodChoice period, int firstDay)
    {
        Fixture fixture = new();

        await fixture.Screen.SetPeriodAsync(period).ConfigureAwait(true);

        Assert.Equal(
            (s_midnight.AddDays(firstDay).ToUnixTimeMilliseconds(), s_midnight.AddDays(1).ToUnixTimeMilliseconds(), 420, Guid.Empty),
            Assert.Single(fixture.Asked));
        Assert.Equal(new DateOnly(2026, 12, 18), fixture.Screen.DayOf(Assert.Single(fixture.Screen.Report!.Days)));
    }

    [Fact]
    public async Task AnOwnRange_IsAskedOnlyWhenItIsValid()
    {
        Fixture fixture = new();
        await fixture.Screen.SetPeriodAsync(CarePeriodChoice.Own).ConfigureAwait(true);
        fixture.Asked.Clear();

        await fixture.Screen.SetOwnRangeAsync(new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 17)).ConfigureAwait(true);
        await fixture.Screen.SetOwnRangeAsync(new DateOnly(2026, 9, 17), new DateOnly(2026, 12, 18)).ConfigureAwait(true);
        Assert.Empty(fixture.Asked);
        Assert.False(fixture.Screen.IsRangeValid);

        await fixture.Screen.SetOwnRangeAsync(new DateOnly(2026, 12, 17), new DateOnly(2026, 12, 18)).ConfigureAwait(true);
        Assert.Equal(s_midnight.AddDays(-1).ToUnixTimeMilliseconds(), Assert.Single(fixture.Asked).From);
    }

    [Fact]
    public async Task ARefusal_LeavesNoFigures_AndSaysWhy()
    {
        Fixture fixture = new() { Status = OpStatus.Forbidden };

        await fixture.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Null(fixture.Screen.Report);
        Assert.NotNull(fixture.Screen.ErrorKey);
        Assert.Empty(fixture.Screen.Members);
        Assert.Empty(fixture.Screen.ToCsv(static key => key));
    }

    [Fact]
    public async Task Members_SortByTheChosenColumn_AndTurnRound()
    {
        Fixture fixture = new();
        await fixture.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal([s_binh, s_an], fixture.Screen.Members.Select(static m => m.MemberId));
        fixture.Screen.Sort(CareMemberColumn.AnsweredWaits);
        Assert.Equal([s_an, s_binh], fixture.Screen.Members.Select(static m => m.MemberId));
        fixture.Screen.Sort(CareMemberColumn.AnsweredWaits);
        Assert.Equal([s_binh, s_an], fixture.Screen.Members.Select(static m => m.MemberId));
        Assert.Equal(TimeSpan.FromHours(1), fixture.Screen.LongestWait);
    }

    [Fact]
    public async Task TheCsv_HoldsWhatIsShown_WithWaitsInSeconds_AndNoLiveFormula()
    {
        Fixture fixture = new();
        await fixture.Screen.LoadAsync().ConfigureAwait(true);

        string csv = fixture.Screen.ToCsv(static key => key);

        Assert.Contains("\"Stats_Open\",\"5\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"Stats_LongestSeconds\",\"3600\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"2026-12-18\",\"1\",\"2\",\"3\",\"4\",\"90\",\"7200\",\"1\",\"2\",\"3\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"Stats_ErasedMember\",\"7\",\"1\",\"61\",\"3\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"'=An\",\"1\",\"9\",\"2\",\"0\"", csv, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(59, "59s")]
    [InlineData(150, "2m")]
    [InlineData(7260, "2h1")]
    public void AWait_IsWrittenInTheLargestUnit(int seconds, string expected)
        => Assert.Equal(
            expected,
            CareDurationFormat.Format(
                TimeSpan.FromSeconds(seconds),
                static key => key switch { "Stats_Seconds" => "{0}s", "Stats_Minutes" => "{0}m", _ => "{0}h{1}" }));
}
