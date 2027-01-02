// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>
/// What each part of the customers section does at each moment it is told of, driven through the workspace. A part or a
/// moment that is added has no column or row here and fails <see cref="EveryPartAndEveryMoment_StandInTheTable"/>.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; view models are disposed via await using.")]
public sealed class CustomerSectionMomentsTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private enum Moment
    {
        RightToHandleLost,
        RightToReadLost,
        ConnectionLost,
        ConnectedAgain,
        AccessWithheld,
        AccessGivenBack,
        ConversationGone,
        Locked,
        Unlocked,
        Disposed,
    }

    // The method of the section that tells the parts of each moment.
    private static readonly Dictionary<Moment, string> s_told = new()
    {
        [Moment.RightToHandleLost] = "PermissionsChanged",
        [Moment.RightToReadLost] = "PermissionsChanged",
        [Moment.ConnectionLost] = "Disconnected",
        [Moment.ConnectedAgain] = "Reconnected",
        [Moment.AccessWithheld] = "AccessChanged",
        [Moment.AccessGivenBack] = "AccessChanged",
        [Moment.ConversationGone] = "ConversationGone",
        [Moment.Locked] = "SetLocked",
        [Moment.Unlocked] = "SetLocked",
        [Moment.Disposed] = "DisposeAsync",
    };

    // Stages, card, badge, list, book, details; each moment with the list on screen and with the book. "read": the part asked
    // the server again. A list and a book show their rows, "offline" when they say those may be old. At the lock the list
    // has a read under way.
    private static readonly Row[] s_table =
    [
        new(Moment.RightToHandleLost, false, "read", "card", "[1], read", "1 rows, read", "0 rows", "shown"),
        new(Moment.RightToHandleLost, true, "read", "card", "[1], read", "0 rows", "1 rows", "shown"),
        new(Moment.RightToReadLost, false, "read", "no card", "[]", "0 rows", "0 rows", "hidden"),
        new(Moment.RightToReadLost, true, "read", "no card", "[]", "0 rows", "0 rows", "hidden"),
        new(Moment.ConnectionLost, false, "-", "card, may edit", "[1]", "1 rows, offline", "0 rows", "shown, may edit"),
        new(Moment.ConnectionLost, true, "-", "card, may edit", "[1]", "0 rows", "1 rows, offline", "shown, may edit"),
        new(Moment.ConnectedAgain, false, "read", "card, may edit, read", "[1], read", "1 rows, read", "0 rows", "shown, may edit, read"),
        new(Moment.ConnectedAgain, true, "read", "card, may edit, read", "[1], read", "0 rows", "1 rows, read", "shown, may edit, read"),
        new(Moment.AccessWithheld, false, "-", "no card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.AccessWithheld, true, "-", "no card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.AccessGivenBack, false, "-", "no card, may edit", "[1]", "1 rows, read", "0 rows", "hidden"),
        new(Moment.AccessGivenBack, true, "-", "no card, may edit", "[1]", "0 rows", "1 rows, read", "hidden"),
        new(Moment.ConversationGone, false, "-", "no card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.ConversationGone, true, "-", "no card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.Locked, false, "-", "card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.Locked, true, "-", "card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.Unlocked, false, "-", "card, may edit", "[1]", "1 rows, read", "0 rows", "shown, may edit, read"),
        new(Moment.Unlocked, true, "-", "card, may edit", "[1]", "0 rows", "1 rows, read", "shown, may edit, read"),
        new(Moment.Disposed, false, "-", "card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
        new(Moment.Disposed, true, "-", "card, may edit", "[1]", "0 rows", "0 rows", "hidden"),
    ];

    [Fact]
    public void EveryPartAndEveryMoment_StandInTheTable()
    {
        Type section = typeof(WorkspaceViewModel).Assembly.GetType("Nx.UI.ViewModels.Workspace.Customers.CustomerSection", throwOnError: true)!;
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        string[] parts = [.. typeof(Row).GetProperties().Select(static p => p.Name).Except([nameof(Row.Moment), nameof(Row.Book)]).Order(StringComparer.Ordinal)];

        // A part held in a plain field would be told of nothing here, so every field is that of a property.
        Assert.Equal(
            parts,
            section.GetFields(Own).Select(static f => f.Name.TrimStart('<').Split('>')[0]).Order(StringComparer.Ordinal));
        Assert.All(section.GetFields(Own), static f => Assert.True(f.IsDefined(typeof(CompilerGeneratedAttribute))));
        Assert.Equal(
            s_told.Values.Distinct().Order(StringComparer.Ordinal),
            section.GetMethods(Own).Where(static m => !m.IsSpecialName && !m.Name.StartsWith('<')).Select(static m => m.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Enum.GetValues<Moment>(), s_told.Keys.Order());
        Assert.Equal(
            Enum.GetValues<Moment>().SelectMany(static m => new[] { (m, false), (m, true) }),
            s_table.Select(static r => (r.Moment, r.Book)));
    }

    [Fact]
    public async Task EveryPart_DoesAtEveryMoment_WhatTheTableSays()
    {
        List<Row> seen = [];
        foreach (Moment moment in Enum.GetValues<Moment>())
        {
            foreach (bool book in (bool[])[false, true])
            {
                seen.Add(await ObserveAsync(moment, book).ConfigureAwait(true));
            }
        }

        Assert.Equal(string.Join('\n', s_table.AsEnumerable()), string.Join('\n', seen));
    }

    private static async Task<Row> ObserveAsync(Moment moment, bool book)
    {
        FakeTimeProvider time = new(s_now);
        FakeCustomerCareClient care = new();
        FakeCustomerBook customers = new();
        Guid contact = ChannelVmFixture.Contact;
        care.Customers.Add(new CustomerListEntry(
            "Lan",
            ChannelVmFixture.Room,
            ChannelKind.ZaloPersonal,
            [ChannelSessionFixture.Me],
            new CustomerDeal(Guid.CreateVersion7(), contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 1),
            new CustomerTask(Guid.CreateVersion7(), contact, ChannelVmFixture.Room, FollowUpKind.Call, string.Empty, s_now.AddDays(-1), 1, null) { MemberId = ChannelSessionFixture.Me },
            new CustomerListKey(contact, true, s_now.AddDays(-1).ToUnixTimeMilliseconds())));
        customers.Customers.Add(new CustomerBookRow { ContactId = contact, Name = "Lan", ConversationId = ChannelVmFixture.Room });
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]), withConnection: true, withAccess: true);
        _ = session.CustomerCareClient.Returns(care);
        _ = session.CustomerBook.Returns(customers);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        ICustomerAccessWorkspaceSession access = (ICustomerAccessWorkspaceSession)session;

        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            if (book)
            {
                vm.Customers.ShowBookCommand.Execute(null);
            }
            else
            {
                vm.Customers.ShowListCommand.Execute(null);
            }

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
            if (book)
            {
                vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
            }
            else
            {
                vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);
            }

            time.Advance(TimeSpan.FromSeconds(5));

            // The lock meets a read of the list under way.
            TaskCompletionSource held = new();
            if (!book && moment is Moment.Locked or Moment.Unlocked)
            {
                care.HoldList = held;
                vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[3]);
            }

            // What the moment undoes happens first, and is not observed.
            switch (moment)
            {
                case Moment.ConnectedAgain:
                    Connection(WorkspaceConnectionState.Reconnecting);
                    break;
                case Moment.AccessGivenBack:
                    access.CustomerAccessChanged += Raise.Event<Action<bool>>(true);
                    break;
                case Moment.Unlocked:
                    vm.SetCustomerBookLocked(true);
                    break;
                case Moment.RightToHandleLost:
                case Moment.RightToReadLost:
                case Moment.ConnectionLost:
                case Moment.AccessWithheld:
                case Moment.ConversationGone:
                case Moment.Locked:
                case Moment.Disposed:
                default:
                    break;
            }

            int pipelineReads = care.PipelineReads;
            int dealReads = DealReads();
            int badgeReads = BadgeReads();
            int listReads = care.Requests.Count - badgeReads;
            int bookReads = customers.Requests.Count;
            int detailReads = customers.DetailsRead.Count;

            switch (moment)
            {
                case Moment.RightToHandleLost:
                    Grant(OmnichannelPermissions.Read);
                    break;
                case Moment.RightToReadLost:
                    Grant();
                    break;
                case Moment.ConnectionLost:
                    Connection(WorkspaceConnectionState.Reconnecting);
                    break;
                case Moment.ConnectedAgain:
                    Connection(WorkspaceConnectionState.Connected);
                    break;
                case Moment.AccessWithheld:
                    access.CustomerAccessChanged += Raise.Event<Action<bool>>(true);
                    break;
                case Moment.AccessGivenBack:
                    access.CustomerAccessChanged += Raise.Event<Action<bool>>(false);
                    break;
                case Moment.ConversationGone:
                    session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(ChannelVmFixture.Room);
                    break;
                case Moment.Locked:
                    vm.SetCustomerBookLocked(true);
                    break;
                case Moment.Unlocked:
                    vm.SetCustomerBookLocked(false);
                    break;
                case Moment.Disposed:
                    await vm.DisposeAsync().ConfigureAwait(true);

                    // Nothing listens any more, so what is pushed afterwards reads nothing.
                    Assert.Equal((0, 0, 0, false), (care.DealListeners, care.TaskListeners, customers.ContactListeners, care.HearsPipelines));
                    care.PushPipelines();
                    customers.PushContact(ChannelVmFixture.Contact, "Lan", "0900000123");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(moment), moment, null);
            }

            held.SetResult();
            await Task.Yield();
            time.Advance(TimeSpan.FromSeconds(5));

            string Read(int before, int after) => after > before ? ", read" : string.Empty;
            return new Row(
                moment,
                book,
                Stages: care.PipelineReads > pipelineReads ? "read" : "-",
                CustomerCare: (vm.CustomerCare.IsVisible ? "card" : "no card")
                    + (vm.CustomerCare.CanEdit ? ", may edit" : string.Empty) + Read(dealReads, DealReads()),
                CustomerDue: "[" + vm.CustomerDue.Text + "]" + Read(badgeReads, BadgeReads()),
                Customers: string.Create(CultureInfo.InvariantCulture, $"{vm.Customers.Rows.Count} rows")
                    + (vm.Customers.IsOffline ? ", offline" : string.Empty) + Read(listReads, care.Requests.Count - BadgeReads()),
                CustomerBook: string.Create(CultureInfo.InvariantCulture, $"{vm.CustomerBook.Rows.Count} rows")
                    + (vm.CustomerBook.IsOffline ? ", offline" : string.Empty) + Read(bookReads, customers.Requests.Count),
                RecordDetails: (vm.RecordDetails.IsVisible ? "shown" : "hidden")
                    + (vm.RecordDetails.CanEdit ? ", may edit" : string.Empty) + Read(detailReads, customers.DetailsRead.Count));
        }

        // The badge asks for the member's own overdue customers through the same read as the list.
        int BadgeReads() => care.Requests.Count(static r => r.Request is { Filter: CustomerListFilter.Overdue, Mine: true });

        int DealReads() => care.Calls.Count(static c => c.StartsWith("deals ", StringComparison.Ordinal));

        void Connection(WorkspaceConnectionState state)
            => connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(state);

        void Grant(params string[] permissions)
        {
            OmnichannelPermissionSet set = OmnichannelPermissionSet.Create(permissions);
            _ = session.OmnichannelPermissions.Returns(set);
            session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(set);
        }
    }

    // One moment in one view of the section, and a column for each part of it.
    private sealed record Row(
        Moment Moment,
        bool Book,
        string Stages,
        string CustomerCare,
        string CustomerDue,
        string Customers,
        string CustomerBook,
        string RecordDetails);
}
