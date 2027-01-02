// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

public sealed class DealStagesScreenTests
{
    private static async Task<(DealStagesScreen Screen, FakeDealStages Fake)> LoadAsync(params DealStageSnapshot[] stages)
    {
        FakeDealStages fake = new(stages.Length == 0 ? [New, Advise, Quote, Old] : stages);
        DealStagesScreen screen = Screen(fake, () => fake.Client);
        await screen.LoadAsync().ConfigureAwait(true);
        return (screen, fake);
    }

    private static DealStagesScreen Screen(FakeDealStages fake, Func<IDealSocketClient?> client, Func<string, bool>? can = null)
        => new(
            client, can ?? (static _ => true), static () => null, new MemberNames(static () => null, static _ => true),
            static () => Guid.Empty, fake.Time);

    private static DealStageSnapshot[] Many(int count)
        => [.. Enumerable.Range(0, count).Select(i => New with { StageId = Guid.CreateVersion7(), Name = "b" + i, SortOrder = i })];

    // The archive question names the customers on the step; the server still refuses without a target when it must.
    [Theory]
    [InlineData(4, 4, true)]
    [InlineData(0, 0, false)]
    public async Task AskingToArchive_CountsWhoStandsOnTheStep(int standing, int expected, bool asksWhere)
    {
        FakeDealStages fake = new(New, Advise);
        ICustomerSocketClient customers = Substitute.For<ICustomerSocketClient>();
        _ = customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new CustomerTotalsOutcome(
            OpStatus.Ok, standing, 0, 0, 0, standing == 0 ? [] : [new CustomerStageTotalSnapshot(Advise.StageId, standing, 0)], 0, 0, 0)));
        using DealStagesScreen screen = new(
            () => fake.Client, static _ => true, static () => null, new MemberNames(static () => null, static _ => true),
            static () => Guid.Empty, fake.Time, () => customers);
        await screen.LoadAsync();

        await screen.RequestArchiveAsync(Advise);

        Assert.Equal(expected, screen.Standing);
        Assert.Equal(asksWhere, screen.NeedsMoveTarget);
        _ = await customers.Received(1).GetCustomerTotalsAsync(false, Arg.Any<long>(), Advise.PipelineId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Load_AsksOnceWithArchived_AndKeepsTheServersOrder()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync(Quote, New, Old, Advise);

        _ = await fake.Client.Received(1).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
        Assert.Equal([Quote, New, Advise], screen.Active);
        Assert.Equal([Old], screen.Archived);
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationRead, false)]
    [InlineData(AdminPermissions.ConversationAssign, true)]
    public void CanManage_FollowsTheAssignRight(string permission, bool expected)
    {
        using DealStagesScreen screen = Screen(new FakeDealStages(), static () => null, new PermissionSet([permission]).Has);

        Assert.Equal(expected, screen.CanManage);
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationAssign, true)]
    [InlineData(AdminPermissions.ConversationRead, false)]
    public void Navigation_OffersThePageWithTheAssignRightOnly(string permission, bool shown)
        => Assert.Equal(shown, NavItem.For(new PermissionSet([permission]).Has).Any(static item => item.Href == "deal-stages"));

    [Theory]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    [InlineData(OpStatus.Fault, "Error_Generic")]
    public async Task Load_Refused_IsExplained(OpStatus status, string key)
    {
        FakeDealStages fake = new();
        fake.Returns(status);
        using DealStagesScreen screen = Screen(fake, () => fake.Client);

        await screen.LoadAsync();

        Assert.Equal(key, screen.ListErrorKey);
        Assert.False(screen.IsLoaded);
        fake.Change([New]);
        Assert.True(screen.IsLoaded);
        Assert.Null(screen.ListErrorKey);
    }

    [Fact]
    public async Task ASignalDuringALoad_IsReadOnceMore_AndTheOlderReplyDoesNotWin()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        TaskCompletionSource<ListDealPipelinesOutcome> pending = new();
        _ = fake.Client.ListDealPipelinesAsync(true, Arg.Any<CancellationToken>()).Returns(pending.Task);
        int changed = 0;
        screen.Changed += () => changed++;

        Task load = screen.LoadAsync();
        fake.Change(New with { Name = "Mới hơn" });
        pending.SetResult(new ListDealPipelinesOutcome(OpStatus.Ok, [Sales([New])]));
        await load.ConfigureAwait(true);

        Assert.Equal("Mới hơn", Assert.Single(screen.Active).Name);
        Assert.True(changed > 0);
    }

    [Fact]
    public async Task Reconnect_ListsOnTheNewClient_DropsTheOldSubscription_AndKeepsTheText()
    {
        FakeDealStages first = new(New);
        FakeDealStages second = new(New with { Name = "Sau khi nối lại" });
        FakeDealStages current = first;
        DealStagesScreen screen = Screen(first, () => current.Client);
        second.Time = first.Time;
        await screen.LoadAsync();
        screen.OpenEdit(New);
        screen.Draft!.Name = "Của tôi";

        current = second;
        await screen.LoadAsync();

        first.Subscription.Received(1).Dispose();
        _ = await second.Client.Received(1).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
        Assert.Equal("Của tôi", screen.Draft.Name);
        Assert.True(screen.ChangedElsewhere);
        screen.Dispose();
        second.Subscription.Received(1).Dispose();
    }

    [Fact]
    public async Task WithoutAConnection_EveryActionSaysSo_AndSendsNothing()
    {
        FakeDealStages fake = new(New, Advise, Old);
        IDealSocketClient? live = fake.Client;
        using DealStagesScreen screen = Screen(fake, () => live);
        await screen.LoadAsync();
        live = null;
        screen.OpenEdit(New);
        _ = screen.RequestArchiveAsync(Advise);

        Assert.False(await screen.SaveAsync());
        Assert.False(await screen.ConfirmArchiveAsync());
        Assert.Equal("Error_Network", screen.EditorErrorKey);
        Assert.Equal("Error_Network", screen.ArchiveErrorKey);
        Assert.False(await screen.MoveAsync(New, 1));
        Assert.Equal("Error_Network", screen.ListActionErrorKey);
        _ = screen.RequestArchiveAsync(Advise);
        Assert.Null(screen.ListActionErrorKey);
        Assert.False(await screen.RestoreAsync(Old));
        Assert.Equal("Error_Network", screen.ListActionErrorKey);
        await screen.LoadAsync();

        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertDealStageAsync(default, default!, default, default);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveDealStageAsync(default, default, default, default);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ReorderDealStagesAsync(default!, default);
        _ = await fake.Client.Received(1).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ADroppedRequest_IsANetworkError_AndTheTextStays()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.UpsertDealStageAsync(default, default!, default, default)
            .ReturnsForAnyArgs<Task<UpsertDealStageOutcome>>(static _ => throw new IOException("gone"));
        screen.OpenCreate();
        screen.Draft!.Name = "Chốt";

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Error_Network", screen.EditorErrorKey);
        Assert.Equal("Chốt", screen.Draft?.Name);
    }

    [Fact]
    public async Task Save_SendsTheTrimmedNameAndColour_ThenReloads()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenEdit(Advise);
        screen.Draft!.Name = "  Gọi lại ";
        screen.Draft.ColorArgb = 0xFF123456;

        Assert.True(await screen.SaveAsync());

        _ = await fake.Client.Received(1).UpsertDealStageAsync(Advise.StageId, "Gọi lại", 0xFF123456, PipelineId, Arg.Any<CancellationToken>());
        _ = await fake.Client.Received(2).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
        Assert.Null(screen.Draft);
    }

    [Theory]
    [InlineData("   ", "DealStages_Error_Name")]
    [InlineData("12345678901234567890123456789012345678901", "DealStages_Error_Name")]
    [InlineData(" tu VAN ", "DealStages_Error_Duplicate")]
    public async Task Save_ANameTheServerWouldRefuse_IsExplainedWithoutARequest(string name, string key)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenCreate();
        screen.Draft!.Name = name;

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertDealStageAsync(default, default!, default, default);
    }

    [Theory]
    [InlineData("1234567890123456789012345678901234567890")]
    [InlineData("x")]
    [InlineData("Hẹn thử")] // An archived step does not hold its name.
    public async Task Save_ANameWithinTheRules_IsSent(string name)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenCreate();
        screen.Draft!.Name = name;

        Assert.True(await screen.SaveAsync());

        _ = await fake.Client.Received(1).UpsertDealStageAsync(Guid.Empty, name, TagColor.Palette[0].Argb, PipelineId, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public async Task Save_ANewStep_StopsAtEightInUse(int inUse, bool sent)
    {
        (DealStagesScreen screen, _) = await LoadAsync([.. Many(inUse), Old]);
        screen.OpenCreate();
        screen.Draft!.Name = "Thêm";

        Assert.Equal(sent, await screen.SaveAsync());

        Assert.Equal(sent ? null : "DealStages_Error_Limit", screen.EditorErrorKey);
    }

    [Fact]
    public async Task Save_ARenameAtTheLimit_IsSent()
    {
        DealStageSnapshot[] full = Many(8);
        (DealStagesScreen screen, _) = await LoadAsync(full);
        screen.OpenEdit(full[0]);
        screen.Draft!.Name = "B0";

        Assert.True(await screen.SaveAsync());
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "DealStages_Error_Duplicate")]
    [InlineData(OpStatus.Invalid, "DealStages_Error_Invalid")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Save_Refused_ExplainsAndKeepsTheText(OpStatus status, string key)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.UpsertDealStageAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new UpsertDealStageOutcome(status, Guid.Empty)));
        screen.OpenCreate();
        screen.Draft!.Name = "Chốt";

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        Assert.Equal(status == OpStatus.Conflict ? FormField.Name : FormField.None, screen.FieldInError);
        Assert.Equal("Chốt", screen.Draft?.Name);
    }

    [Fact]
    public async Task RemoteChange_ToTheEditedStep_BlocksSaveUntilAVersionIsChosen()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenEdit(Advise);
        screen.Draft!.Name = "Của tôi";

        fake.Change([New, Advise with { Name = "Của người khác" }]);

        Assert.True(screen.ChangedElsewhere);
        Assert.Equal("DealStages_ChangedElsewhere", screen.ChangedElsewhereKey);
        Assert.Equal("Của tôi", screen.Draft.Name);
        Assert.False(await screen.SaveAsync());
        _ = await fake.Client.DidNotReceiveWithAnyArgs().UpsertDealStageAsync(default, default!, default, default);

        screen.KeepMine();
        Assert.False(screen.ChangedElsewhere);
        Assert.Equal("Của tôi", screen.Draft.Name);
        fake.Change([New, Advise with { Name = "Lần nữa" }]);
        screen.TakeTheirs();
        Assert.Equal("Lần nữa", screen.Draft.Name);
        Assert.False(screen.ChangedElsewhere);
    }

    [Fact]
    public async Task ArchivedMeanwhile_AndKept_TheSaveSaysTheStepStaysArchived()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenEdit(Advise);
        screen.Draft!.Name = "Của tôi";
        DealStageSnapshot archived = Advise with { IsArchived = true };
        fake.Change([New, archived]);
        screen.KeepMine();
        fake.Returns(OpStatus.Ok, New, archived with { Name = "Của tôi" });

        Assert.True(await screen.SaveAsync());

        Assert.Equal("Toast_DealStageSavedArchived", screen.SavedToastKey);
        screen.OpenEdit(New);
        Assert.True(await screen.SaveAsync());
        Assert.Equal("Toast_DealStageSaved", screen.SavedToastKey);
    }

    [Theory]
    [InlineData(0xFFE53935u, false, "DealStages_ChangedElsewhere")]
    [InlineData(0xFF43A047u, true, "DealStages_ArchivedElsewhere")]
    public async Task RemoteRecolourOrArchive_IsAnnounced(uint colour, bool archived, string key)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenEdit(Advise);
        _ = screen.RequestArchiveAsync(Advise);
        Assert.False(screen.PendingArchiveChanged);

        fake.Change([New, Advise with { ColorArgb = colour, IsArchived = archived }]);

        Assert.True(screen.ChangedElsewhere);
        Assert.True(screen.PendingArchiveChanged);
        Assert.Equal(key, screen.ChangedElsewhereKey);
    }

    [Fact]
    public async Task RemoteReorder_IsNotAChangeOfTheEditedStep()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        screen.OpenEdit(Advise);

        fake.Change([Advise with { SortOrder = 0 }, New with { SortOrder = 1 }]);

        Assert.False(screen.ChangedElsewhere);
    }

    [Theory]
    [InlineData(1, -1, "1,0,2")]
    [InlineData(1, 1, "0,2,1")]
    public async Task Move_SendsEveryStepInUseInTheNewOrder_ThenReloads(int index, int offset, string order)
    {
        ArgumentNullException.ThrowIfNull(order);
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        DealStageSnapshot[] active = [New, Advise, Quote];
        IReadOnlyList<Guid>? sent = null;
        _ = fake.Client.ReorderDealStagesAsync(Arg.Do<IReadOnlyList<Guid>>(ids => sent = ids), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));

        Assert.True(await screen.MoveAsync(active[index], offset));

        Assert.Equal([.. order.Split(',').Select(i => active[int.Parse(i, System.Globalization.CultureInfo.InvariantCulture)].StageId)], sent);
        _ = await fake.Client.Received(2).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Move_PastAnEndOrOfAStepNotInUse_SendsNothing()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();

        Assert.False(await screen.MoveAsync(New, -1));
        Assert.False(await screen.MoveAsync(Quote, 1));
        Assert.False(await screen.MoveAsync(Old, -1));

        _ = await fake.Client.DidNotReceiveWithAnyArgs().ReorderDealStagesAsync(default!, default);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "DealStages_Error_Order")]
    [InlineData(OpStatus.Invalid, "DealStages_Error_Order")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Move_Refused_IsExplained_AndTheStepsAreReadAgain(OpStatus status, string key)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ReorderDealStagesAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(status));

        Assert.False(await screen.MoveAsync(New, 1));

        Assert.Equal(key, screen.ListActionErrorKey);
        _ = await fake.Client.Received(2).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhileARequestIsInFlight_NoOtherActionStarts()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        TaskCompletionSource<OpStatus> pending = new();
        _ = fake.Client.ReorderDealStagesAsync(default!, default).ReturnsForAnyArgs(pending.Task);
        screen.OpenEdit(New);
        _ = screen.RequestArchiveAsync(Advise);

        Task<bool> move = screen.MoveAsync(New, 1);
        fake.Change([New with { Name = "Khác" }, Advise with { Name = "Khác nữa" }, Quote]);

        Assert.True(screen.IsBusy);
        Assert.False(screen.ChangedElsewhere);
        Assert.False(screen.PendingArchiveChanged);
        Assert.False(await screen.SaveAsync());
        Assert.False(await screen.ConfirmArchiveAsync());
        Assert.False(await screen.RestoreAsync(Old));
        Assert.False(await screen.MoveAsync(Advise, 1));
        _ = await fake.Client.ReceivedWithAnyArgs(1).ReorderDealStagesAsync(default!, default);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveDealStageAsync(default, default, default, default);

        pending.SetResult(OpStatus.Ok);
        Assert.True(await move.ConfigureAwait(true));
    }

    [Fact]
    public async Task Archive_WithoutOpenDeals_NamesNoTarget()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = screen.RequestArchiveAsync(Advise);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveDealStageAsync(default, default, default, default);

        Assert.True(await screen.ConfirmArchiveAsync());

        _ = await fake.Client.Received(1).ArchiveDealStageAsync(Advise.StageId, true, Guid.Empty, Arg.Any<CancellationToken>());
        _ = await fake.Client.Received(2).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
        Assert.Null(screen.PendingArchive);
        Assert.False(screen.NeedsMoveTarget);
    }

    [Fact]
    public async Task Archive_WithOpenDeals_AsksWhereTheyGo_ThenNamesIt()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict), Task.FromResult(OpStatus.Ok));
        _ = screen.RequestArchiveAsync(Advise);

        Assert.False(await screen.ConfirmArchiveAsync());

        Assert.True(screen.NeedsMoveTarget);
        Assert.Null(screen.ArchiveErrorKey);
        Assert.Equal([New, Quote], screen.MoveTargets);
        Assert.False(await screen.ConfirmArchiveAsync());
        Assert.Equal("DealStages_Error_Target", screen.ArchiveErrorKey);

        screen.MoveToStageId = Quote.StageId;
        Assert.True(await screen.ConfirmArchiveAsync());

        _ = await fake.Client.Received(1).ArchiveDealStageAsync(Advise.StageId, true, Quote.StageId, Arg.Any<CancellationToken>());
        _ = await fake.Client.ReceivedWithAnyArgs(2).ArchiveDealStageAsync(default, default, default, default);
    }

    // The store refuses the whole archive when a deal on the step is of a customer the member does not see.
    [Theory]
    [InlineData(AdminPermissions.ConversationRead, true)]
    [InlineData(AdminPermissions.ConversationAssign, false)]
    public async Task Archive_RefusedForAnUnseenCustomer_OffersNoMove(string permission, bool blocked)
    {
        FakeDealStages fake = new(New, Advise, Quote, Old);
        using DealStagesScreen screen = Screen(fake, () => fake.Client, new PermissionSet([permission]).Has);
        await screen.LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict), Task.FromResult(OpStatus.Forbidden));
        _ = screen.RequestArchiveAsync(Advise);
        Assert.False(await screen.ConfirmArchiveAsync());
        screen.MoveToStageId = Quote.StageId;

        Assert.False(await screen.ConfirmArchiveAsync());

        Assert.Equal(blocked, screen.ArchiveBlocked);
        Assert.Equal(!blocked, screen.NeedsMoveTarget);
        Assert.Equal(blocked ? "Crm_ArchiveBlocked" : "Error_Forbidden", screen.ArchiveErrorKey);
    }

    [Fact]
    public async Task Archive_TheChosenTargetArchivedMeanwhile_AsksAgain()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        _ = screen.RequestArchiveAsync(Advise);
        _ = await screen.ConfirmArchiveAsync();
        screen.MoveToStageId = Quote.StageId;

        fake.Change([New, Advise, Quote with { IsArchived = true }]);

        Assert.Equal(Guid.Empty, screen.MoveToStageId);
        Assert.False(await screen.ConfirmArchiveAsync());
        Assert.Equal("DealStages_Error_Target", screen.ArchiveErrorKey);
    }

    [Fact]
    public async Task Archive_RefusedWithATargetNamed_IsExplained()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        _ = screen.RequestArchiveAsync(Advise);
        _ = await screen.ConfirmArchiveAsync();
        screen.MoveToStageId = New.StageId;

        Assert.False(await screen.ConfirmArchiveAsync());

        Assert.Equal("Error_Conflict", screen.ArchiveErrorKey);
        Assert.Equal(Advise, screen.PendingArchive);
    }

    [Fact]
    public async Task Archive_AskedAboutAnotherStep_ForgetsTheTarget()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        _ = screen.RequestArchiveAsync(Advise);
        _ = await screen.ConfirmArchiveAsync();
        screen.MoveToStageId = New.StageId;
        screen.CancelArchive();
        Assert.Null(screen.PendingArchive);

        _ = screen.RequestArchiveAsync(Quote);

        Assert.False(screen.NeedsMoveTarget);
        Assert.Equal(Guid.Empty, screen.MoveToStageId);
        Assert.Null(screen.ArchiveErrorKey);
    }

    [Fact]
    public async Task TheLastStepInUse_CannotBeArchived()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync(New, Old);
        Assert.False(screen.CanArchive(New));
        _ = screen.RequestArchiveAsync(New);

        Assert.False(await screen.ConfirmArchiveAsync());

        Assert.Equal("DealStages_Error_Last", screen.ArchiveErrorKey);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveDealStageAsync(default, default, default, default);
    }

    [Fact]
    public async Task Restore_SendsTheFlag_ThenReloads()
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();

        Assert.True(await screen.RestoreAsync(Old));

        _ = await fake.Client.Received(1).ArchiveDealStageAsync(Old.StageId, false, Guid.Empty, Arg.Any<CancellationToken>());
        _ = await fake.Client.Received(2).ListDealPipelinesAsync(true, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(8, "x", "DealStages_Error_Limit")]
    [InlineData(2, "B1", "DealStages_Error_RestoreDuplicate")]
    public async Task Restore_AgainstTheRules_IsExplainedWithoutARequest(int inUse, string name, string key)
    {
        DealStageSnapshot archived = Old with { Name = name };
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync([.. Many(inUse), archived]);

        Assert.False(await screen.RestoreAsync(archived));

        Assert.Equal(key, screen.ListActionErrorKey);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().ArchiveDealStageAsync(default, default, default, default);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "DealStages_Error_RestoreDuplicate")]
    [InlineData(OpStatus.Invalid, "DealStages_Error_Limit")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Restore_Refused_IsExplained(OpStatus status, string key)
    {
        (DealStagesScreen screen, FakeDealStages fake) = await LoadAsync();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(status));

        Assert.False(await screen.RestoreAsync(Old));

        Assert.Equal(key, screen.ListActionErrorKey);
    }
}
