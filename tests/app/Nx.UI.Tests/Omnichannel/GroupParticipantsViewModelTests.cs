// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

public sealed class GroupParticipantsViewModelTests
{
    private static readonly Guid s_groupA = Guid.Parse("01930000-0000-7000-8000-0000000a0001");
    private static readonly Guid s_groupB = Guid.Parse("01930000-0000-7000-8000-0000000a0002");

    private sealed class FakeGroupParticipantClient : IGroupParticipantClient
    {
        public List<(Guid ConversationId, CancellationToken Token, TaskCompletionSource<GroupParticipantList> Result)> Calls { get; } = [];

        public Exception? ThrowOnCall { get; set; }

        public Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default)
        {
            if (this.ThrowOnCall is not null)
            {
                throw this.ThrowOnCall;
            }

            TaskCompletionSource<GroupParticipantList> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this.Calls.Add((conversationId, ct, tcs));
            return tcs.Task;
        }
    }

    private static GroupParticipantList Ok(int memberCount, bool truncated, params string[] names)
    {
        List<GroupParticipantItem> items = [];
        for (int i = 0; i < names.Length; i++)
        {
            items.Add(new GroupParticipantItem("uid-" + i, names[i], DateTimeOffset.UnixEpoch));
        }

        return new GroupParticipantList(OpStatus.Ok, memberCount, truncated, items);
    }

    private static GroupParticipantList Fault() => new(OpStatus.Fault, 0, false, []);

    private static async Task Settle(Task task) => await task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(condition());
    }

    private static GroupParticipantsViewModel Create(FakeGroupParticipantClient? client, Func<bool>? open = null, TimeProvider? time = null)
        => new(client, new LocalizationService(), open ?? (() => true), time ?? TimeProvider.System);

    [Fact]
    public async Task Load_GroupConversationWithDetailsOpen_FillsItemsAndInitials()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);

        vm.SetConversation(s_groupA, true);
        Assert.True(vm.IsLoading);
        _ = Assert.Single(client.Calls);
        Assert.Equal(s_groupA, client.Calls[0].ConversationId);
        client.Calls[0].Result.SetResult(Ok(2, false, "Nguyễn Văn An", "Lê Hoa"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        Assert.Equal(2, vm.Items.Count);
        Assert.Equal("Nguyễn Văn An", vm.Items[0].DisplayName);
        Assert.False(string.IsNullOrEmpty(vm.Items[0].Initials));
        Assert.True(vm.HasItems);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.HasError);
        _ = Assert.Single(client.Calls);
    }

    [Fact]
    public async Task Load_Items_ExposeNoRawProviderId()
    {
        (GroupParticipantsViewModel vm, _) = await Loaded(Ok(1, false, "An")).ConfigureAwait(true);
        using (vm)
        {
            GroupParticipantItemViewModel item = Assert.Single(vm.Items);

            foreach (System.Reflection.PropertyInfo property in typeof(GroupParticipantItemViewModel).GetProperties())
            {
                Assert.DoesNotContain("uid-0", property.GetValue(item)?.ToString() ?? string.Empty, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Load_DetailsClosed_DoesNotCallTheClient()
    {
        FakeGroupParticipantClient client = new();
        bool open = false;
        using GroupParticipantsViewModel vm = Create(client, () => open);

        vm.SetConversation(s_groupA, true);
        Assert.Empty(client.Calls);

        open = true;
        vm.NotifyDetailsOpenChanged();
        _ = Assert.Single(client.Calls);
        client.Calls[0].Result.SetResult(Ok(1, false, "An"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);
    }

    [Fact]
    public void NonGroupConversation_IsHidden_AndNeverCallsTheClient()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);

        vm.SetConversation(s_groupA, false);

        Assert.False(vm.IsVisible);
        Assert.Empty(client.Calls);
    }

    [Fact]
    public void NullClient_IsHidden_AndSetConversationDoesNotThrow()
    {
        using GroupParticipantsViewModel vm = Create(null);

        vm.SetConversation(s_groupA, true);

        Assert.False(vm.IsVisible);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task SwitchingConversation_CancelsTheRunningLoad_AndDropsItsLateResult()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);

        vm.SetConversation(s_groupA, true);
        vm.SetConversation(s_groupB, true);

        Assert.True(client.Calls[0].Token.IsCancellationRequested);
        Assert.Equal(2, client.Calls.Count);
        client.Calls[0].Result.SetResult(Ok(1, false, "Late Name"));
        await Task.Delay(50).ConfigureAwait(true);
        Assert.Empty(vm.Items);

        client.Calls[1].Result.SetResult(Ok(1, false, "Name B"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);
        Assert.Equal("Name B", Assert.Single(vm.Items).DisplayName);
    }

    [Fact]
    public async Task SwitchingConversation_ClearsItemsImmediately()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);
        vm.SetConversation(s_groupA, true);
        client.Calls[0].Result.SetResult(Ok(1, false, "An"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        vm.SetConversation(s_groupB, true);

        Assert.Empty(vm.Items);
        Assert.False(vm.HasItems);
        Assert.Equal(string.Empty, vm.CountText);
    }

    [Fact]
    public async Task Empty_ShowsEmptyState()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);
        vm.SetConversation(s_groupA, true);

        client.Calls[0].Result.SetResult(Ok(0, false));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        Assert.False(vm.HasItems);
        Assert.False(vm.HasError);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task NonOkStatus_ShowsErrorState_AndRetryReloads()
    {
        FakeGroupParticipantClient client = new();
        using GroupParticipantsViewModel vm = Create(client);
        vm.SetConversation(s_groupA, true);

        client.Calls[0].Result.SetResult(Fault());
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);
        Assert.Empty(vm.Items);
        Assert.False(vm.IsLoading);

        Task retry = vm.RetryCommand.ExecuteAsync(null);
        Assert.Equal(2, client.Calls.Count);
        client.Calls[1].Result.SetResult(Ok(1, false, "An"));
        await Settle(retry).ConfigureAwait(true);

        Assert.True(vm.HasItems);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task ThrownException_ShowsErrorState_WithoutLeakingTheMessage()
    {
        FakeGroupParticipantClient client = new() { ThrowOnCall = new InvalidOperationException("secret-name") };
        using GroupParticipantsViewModel vm = Create(client);

        vm.SetConversation(s_groupA, true);
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        Assert.DoesNotContain("secret-name", vm.CountText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", vm.ErrorText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", vm.PartialHint, StringComparison.Ordinal);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Count_NofM_WhenSomeParticipantsAreUnknown()
    {
        (GroupParticipantsViewModel vm, LocalizationService loc) = await Loaded(Ok(5, false, "An", "Hoa")).ConfigureAwait(true);
        using GroupParticipantsViewModel owned = vm;

        Assert.Equal(loc.Format("GroupParticipantsCountFormat", 2, 5), vm.CountText);
        Assert.True(vm.IsPartial);
        Assert.Equal(loc.GroupParticipantsPartialHint, vm.PartialHint);
    }

    [Fact]
    public async Task Count_Truncated_ShowsHintEvenWhenCountsMatch()
    {
        (GroupParticipantsViewModel vm, _) = await Loaded(Ok(2, true, "An", "Hoa")).ConfigureAwait(true);
        using GroupParticipantsViewModel owned = vm;

        Assert.True(vm.IsPartial);
        Assert.NotEqual(string.Empty, vm.PartialHint);
    }

    [Fact]
    public async Task Count_AllKnown_HasNoHint()
    {
        (GroupParticipantsViewModel vm, _) = await Loaded(Ok(2, false, "An", "Hoa")).ConfigureAwait(true);
        using GroupParticipantsViewModel owned = vm;

        Assert.False(vm.IsPartial);
        Assert.Equal(string.Empty, vm.PartialHint);
    }

    [Fact]
    public async Task Count_UnknownTotal_UsesShownOnlyFormat()
    {
        (GroupParticipantsViewModel vm, LocalizationService loc) = await Loaded(Ok(0, false, "An", "Hoa")).ConfigureAwait(true);
        using GroupParticipantsViewModel owned = vm;

        Assert.Equal(loc.Format("GroupParticipantsShownOnlyFormat", 2), vm.CountText);
        Assert.False(vm.IsPartial);
    }

    [Fact]
    public async Task Count_MoreShownThanTotal_NeverReadsFiveOfThree()
    {
        (GroupParticipantsViewModel vm, LocalizationService loc) = await Loaded(Ok(3, false, "A", "B", "C", "D", "E")).ConfigureAwait(true);
        using GroupParticipantsViewModel owned = vm;

        Assert.Equal(loc.Format("GroupParticipantsCountFormat", 5, 5), vm.CountText);
        Assert.False(vm.IsPartial);
    }

    [Fact]
    public async Task CloseDetails_CancelsAndClearsItems()
    {
        FakeGroupParticipantClient client = new();
        bool open = true;
        using GroupParticipantsViewModel vm = Create(client, () => open);
        vm.SetConversation(s_groupA, true);
        client.Calls[0].Result.SetResult(Ok(1, false, "An"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        open = false;
        vm.NotifyDetailsOpenChanged();

        Assert.Empty(vm.Items);
        Assert.False(vm.HasItems);
    }

    [Fact]
    public async Task ReopenSameConversation_LoadsAgain()
    {
        FakeGroupParticipantClient client = new();
        bool open = true;
        using GroupParticipantsViewModel vm = Create(client, () => open);
        vm.SetConversation(s_groupA, true);
        client.Calls[0].Result.SetResult(Ok(1, false, "An"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);

        open = false;
        vm.NotifyDetailsOpenChanged();
        open = true;
        vm.NotifyDetailsOpenChanged();

        Assert.Equal(2, client.Calls.Count);
        client.Calls[1].Result.SetResult(Ok(1, false, "An"));
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);
    }

    private static async Task<(GroupParticipantsViewModel Vm, LocalizationService Loc)> Loaded(GroupParticipantList list)
    {
        FakeGroupParticipantClient client = new();
        LocalizationService loc = new();
#pragma warning disable CA2000 // Ownership moves to the caller, which disposes it.
        GroupParticipantsViewModel vm = new(client, loc, () => true, TimeProvider.System);
#pragma warning restore CA2000
        vm.SetConversation(s_groupA, true);
        client.Calls[0].Result.SetResult(list);
        await WaitUntil(() => !vm.IsLoading).ConfigureAwait(true);
        return (vm, loc);
    }
}
