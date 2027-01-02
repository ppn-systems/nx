// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Web.ViewModels;
using Nx.Web.ViewModels.Screens.AuditLog;
using Xunit;

namespace Nx.Web.Tests.AuditLog;

public sealed class AuditQueryTests
{
    private static readonly DateOnly s_today = new(2026, 3, 11);
    private static readonly Guid s_actor = Guid.Parse("0b8f3f0e-1111-2222-3333-444455556666");
    private static readonly Guid s_target = Guid.Parse("0b8f3f0e-7777-8888-9999-aaaabbbbcccc");

    [Fact]
    public void DefaultView_HasNoParameters()
    {
        Assert.Equal("audit", AuditQuery.Default(s_today).ToAddress(s_today));
        Assert.Equal(AuditQuery.Default(s_today), AuditQuery.Parse("audit", s_today));
        Assert.Equal(new DateOnly(2026, 3, 5), AuditQuery.Default(s_today).From);
    }

    [Fact]
    public void Address_RoundTrips_WithDatesAndIdsOnly()
    {
        AuditQuery query = new(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 3), AuditQuestion.Roles, AuditAction.None, s_actor, s_target);

        string address = query.ToAddress(s_today);

        Assert.Equal("audit?from=2026-02-01&to=2026-02-03&question=roles&actor=0b8f3f0e-1111-2222-3333-444455556666&target=0b8f3f0e-7777-8888-9999-aaaabbbbcccc", address);
        Assert.Equal(query, AuditQuery.Parse(address, s_today));
        AuditQuery action = AuditQuery.Default(s_today) with { Action = AuditAction.MemberDisabled };
        Assert.Equal("audit?from=2026-03-05&to=2026-03-11&action=13", action.ToAddress(s_today));
        Assert.Equal(action, AuditQuery.Parse(action.ToAddress(s_today), s_today));
    }

    [Fact]
    public void SharedLink_KeepsItsDaysLater()
    {
        string address = AuditQuery.Default(s_today).WithRange(AuditRange.Today, s_today).ToAddress(s_today);

        AuditQuery later = AuditQuery.Parse(address, s_today.AddDays(9));

        Assert.Equal(s_today, later.From);
        Assert.Equal(s_today, later.To);
        Assert.Equal(AuditRange.Custom, later.RangeOn(s_today.AddDays(9)));
    }

    [Theory]
    [InlineData(AuditRange.Today, "2026-03-11")]
    [InlineData(AuditRange.Week, "2026-03-05")]
    [InlineData(AuditRange.Month, "2026-02-10")]
    public void QuickRange_SetsTheDays_AndIsRecognised(AuditRange range, string from)
    {
        AuditQuery query = AuditQuery.Default(s_today).WithRange(range, s_today);

        Assert.Equal(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), query.From);
        Assert.Equal(s_today, query.To);
        Assert.Equal(range, query.RangeOn(s_today));
    }

    [Theory]
    [InlineData("audit?from=2026-03-01")]
    [InlineData("audit?from=2026-03-09&to=2026-03-01")]
    [InlineData("audit?from=abc&to=2026-03-01")]
    [InlineData("audit?actor=Nguyen%20Van%20A")]
    [InlineData("audit?actor=00000000-0000-0000-0000-000000000000")]
    [InlineData("audit?target=")]
    [InlineData("audit?question=everything")]
    [InlineData("audit?action=200")]
    [InlineData("audit?action=13&action=14")]
    [InlineData("audit?question=roles&action=13")]
    public void MalformedAddress_FallsBackToTheDefault(string address)
        => Assert.Equal(AuditQuery.Default(s_today), AuditQuery.Parse(address, s_today));

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public void PlaceInTheList_RoundTrips_AndIsNoFilter(string side)
    {
        DateOnly today = new(2026, 3, 11);
        Guid row = Guid.CreateVersion7();

        AuditQuery query = AuditQuery.Parse($"audit?{side}={row:D}", today);

        Assert.Equal(side == "before" ? (row, Guid.Empty) : (Guid.Empty, row), (query.BeforeId, query.AfterId));
        Assert.Equal(AuditQuery.Default(today), query.Filters);
        Assert.Equal(query, AuditQuery.Parse(query.ToAddress(today), today));
    }

    [Fact]
    public void BothPlaces_FallBackToTheDefault()
    {
        DateOnly today = new(2026, 3, 11);

        Assert.Equal(AuditQuery.Default(today), AuditQuery.Parse($"audit?before={Guid.CreateVersion7():D}&after={Guid.CreateVersion7():D}", today));
    }

    [Fact]
    public void UnknownParameter_IsIgnored()
        => Assert.Equal(AuditAction.MemberDisabled, AuditQuery.Parse("audit?utm=x&action=13", s_today).Action);

    [Fact]
    public void EveryQuestion_CoversKnownActions_AndHasItsOwnWord()
    {
        foreach (AuditQuestion question in AuditQuery.Questions)
        {
            Assert.NotEmpty(AuditQuery.ActionsOf(question));
            Assert.All(AuditQuery.ActionsOf(question), static a => Assert.Contains(a, AuditText.KnownActions));
            AuditQuery query = AuditQuery.Default(s_today) with { Question = question };
            Assert.Equal(query, AuditQuery.Parse(query.ToAddress(s_today), s_today));
        }

        Assert.Equal([AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut], AuditQuery.ActionsOf(AuditQuestion.SignIns));
        Assert.Equal(AuditQuery.Questions.Length, AuditQuery.Questions.Distinct().Count());
    }

    [Fact]
    public void MemberLink_ShowsWhatWasDoneToThatMember_OverThirtyDays()
    {
        Guid member = Guid.CreateVersion7();

        AuditQuery shown = AuditQuery.Parse(AuditQuery.About(member, s_today).ToAddress(s_today), s_today);

        Assert.Equal(member, shown.TargetMemberId);
        Assert.Equal(Guid.Empty, shown.ActorMemberId);
        Assert.Equal(AuditRange.Month, shown.RangeOn(s_today));
    }

    [Fact]
    public void ReturnAddress_KeepsALinkOnlyUntilTheFirstSignIn()
    {
        ReturnAddress link = new();
        link.Remember("audit?action=13");

        Assert.Equal("audit?action=13", link.TakeAfterSignIn());
        Assert.Null(link.TakeAfterSignIn());
        link.Remember("audit?action=14");
        Assert.Null(link.TakeAfterSignIn());

        ReturnAddress other = new();
        other.Remember("members");
        other.Remember("audit");
        Assert.Null(other.TakeAfterSignIn());
    }
}
