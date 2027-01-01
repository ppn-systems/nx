// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Common;
using Nx.Domain.Identity.StaffRecords;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Identity;

/// <summary>What the numbered list of people takes from its packet and puts into its reply.</summary>
public sealed class PagedPeopleWireMapperTests
{
    [Fact]
    public void EveryNewQuestion_ReachesTheQuery()
    {
        Guid role = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        using ListPeople packet = new()
        {
            Page = 2,
            Limit = 30,
            Sort = PeopleSort.LastSignIn,
            Descending = true,
            Department = "Kho",
            RoleId = role,
            AccountIds = [account],
        };

        PeopleQuery query = StaffRecordWireMapper.ToQuery(packet);

        Assert.Equal((2, 30, PeopleSort.LastSignIn, true, "Kho", role), (query.Page, query.Limit, query.Sort, query.Descending, query.Department, query.RoleId));
        Assert.Equal([account], query.AccountIds);
    }

    [Theory]
    [InlineData(0, false, "aa")]
    [InlineData(12, false, "")]
    [InlineData(10_000, true, "")]
    public void TheReply_CarriesTheTotal_AndANumberedPageNoCursor(int total, bool isMore, string nextName)
    {
        PeopleRow row = new(
            Guid.CreateVersion7(), Guid.Empty, "aa", "aa", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
            null, null, StaffMissingFields.None, Guid.Empty)
        {
            StartDate = new DateOnly(2024, 1, 5),
        };
        PeopleOutcome outcome = new(OpStatus.Ok, StaffProtectionState.Unknown, [row], [], true)
        {
            Total = total == 0 ? default : new PageTotal(total, isMore),
            Departments = ["Kho"],
        };
        using ListPeopleReply reply = new();

        StaffRecordWireMapper.Fill(reply, outcome);

        Assert.Equal((total, isMore, nextName, 20240105), (reply.Total, reply.TotalIsMore, reply.NextName, reply.People[0].StartDate));
        Assert.Equal(["Kho"], reply.Departments);
    }
}
