// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class NewDirectChatDialogViewModelTests
{
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_anna = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_tung = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly Guid s_request = Guid.Parse("01930000-0000-7000-8000-00000000e0a1");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public LocalizationService Loc { get; } = new();

        public (ContactRelationshipKind Kind, Guid? RequestId) Relationship { get; set; } = (ContactRelationshipKind.None, null);

        public List<Guid> Started { get; } = [];

        public List<(Guid Id, string Greeting)> FriendRequests { get; } = [];

        public int RefreshCalls { get; private set; }

        public NewDirectChatDialogViewModel Vm { get; }

        public Harness()
        {
            DirectoryStub.Answers(this.Session, [
                    new ConversationMemberItem { MemberId = s_self, DisplayName = "Me" },
                    new ConversationMemberItem { MemberId = s_anna, DisplayName = "Anna" },
                    new ConversationMemberItem { MemberId = s_tung, DisplayName = "Nguyễn Văn Tùng" },
                ], s_self);
            _ = this.Session.Contacts.RespondFriendRequestAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = this.Session.Contacts.CancelFriendRequestAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            this.Vm = new NewDirectChatDialogViewModel(
                this.Session,
                this.Loc,
                NewAccount,
                (id, _) =>
                {
                    this.Started.Add(id);
                    return Task.FromResult(true);
                },
                _ => this.Relationship,
                (id, greeting) =>
                {
                    this.FriendRequests.Add((id, greeting));
                    return Task.CompletedTask;
                },
                () =>
                {
                    this.RefreshCalls++;
                    return Task.CompletedTask;
                },
                this.Time);
        }

        public FakeTimeProvider Time { get; } = new();

        public Task OpenAsync() => this.Vm.OpenCommand.ExecuteAsync(null);

        public async Task SearchAsync(string text)
        {
            this.Vm.SearchQuery = text;
            this.Time.Advance(MemberSearch.Debounce);
            await this.Vm.Search.Settled.ConfigureAwait(true);
        }
    }

    private static ServerAccountDescriptor NewAccount() => new()
    {
        ScopeKey = "0123456789abcdef",
        Server = new PinnedServerEndpoint
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        },
        OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
        OrganizationName = "Organization",
        MemberId = s_self,
        DisplayName = "Tôi",
        EffectivePermissions = new HashSet<string>(),
    };

    [Fact]
    public async Task Open_ResetsQueryAndSetsLocalizedGreetingForTheAccount()
    {
        Harness h = new();
        h.Vm.SearchQuery = "stale";

        await h.OpenAsync();

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(string.Empty, h.Vm.SearchQuery);
        Assert.Equal(h.Loc.Format("ContactsDefaultGreetingFormat", "Tôi"), h.Vm.Greeting);
    }

    [Fact]
    public async Task Open_ListsColleaguesWithoutSelf()
    {
        Harness h = new();

        await h.OpenAsync();

        Assert.Equal(2, h.Vm.Colleagues.Count);
        Assert.DoesNotContain(h.Vm.Colleagues, c => c.MemberId == s_self);
        Assert.False(h.Vm.Search.HasNoMatches);
    }

    [Fact]
    public async Task SearchQuery_FiltersIgnoringDiacriticsAndSaysNobodyMatches()
    {
        Harness h = new();
        await h.OpenAsync();

        await h.SearchAsync("tung");
        Assert.Equal(s_tung, Assert.Single(h.Vm.Colleagues).MemberId);
        Assert.False(h.Vm.Search.HasNoMatches);

        await h.SearchAsync("no-such-person");
        Assert.Empty(h.Vm.Colleagues);
        Assert.True(h.Vm.Search.HasNoMatches);
    }

    [Fact]
    public async Task Refresh_RebuildsRowsFromTheCurrentRelationships()
    {
        Harness h = new();
        await h.OpenAsync();
        Assert.True(h.Vm.Colleagues.All(c => c.CanAddFriend));

        h.Relationship = (ContactRelationshipKind.Friend, null);
        h.Vm.Refresh();

        Assert.True(h.Vm.Colleagues.All(c => c.IsFriend));
    }

    [Fact]
    public async Task Greeting_IsAskedOnlyWhileSomeoneListedCanBeAdded()
    {
        Harness h = new();
        await h.OpenAsync();
        Assert.True(h.Vm.HasSomeoneToAdd);

        h.Relationship = (ContactRelationshipKind.Friend, null);
        h.Vm.Refresh();
        Assert.False(h.Vm.HasSomeoneToAdd);

        h.Relationship = (ContactRelationshipKind.None, null);
        h.Vm.Refresh();
        Assert.True(h.Vm.HasSomeoneToAdd);
    }

    [Fact]
    public async Task AddFriend_PassesMemberIdAndCurrentGreeting()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Greeting = "Chào bạn";

        await h.Vm.Colleagues.Single(c => c.MemberId == s_anna).AddFriendCommand.ExecuteAsync(null);

        Assert.Equal([(s_anna, "Chào bạn")], h.FriendRequests);
    }

    [Fact]
    public async Task AcceptRequest_Ok_RefreshesContacts()
    {
        Harness h = new() { Relationship = (ContactRelationshipKind.PendingIncoming, s_request) };
        await h.OpenAsync();

        await h.Vm.Colleagues[0].AcceptRequestCommand.ExecuteAsync(null);

        _ = await h.Session.Contacts.Received(1).RespondFriendRequestAsync(s_request, true, Arg.Any<CancellationToken>());
        Assert.Equal(1, h.RefreshCalls);
    }

    [Fact]
    public async Task AcceptRequest_Failure_DoesNotRefreshContacts()
    {
        Harness h = new() { Relationship = (ContactRelationshipKind.PendingIncoming, s_request) };
        _ = h.Session.Contacts.RespondFriendRequestAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);
        await h.OpenAsync();

        await h.Vm.Colleagues[0].AcceptRequestCommand.ExecuteAsync(null);

        Assert.Equal(0, h.RefreshCalls);
    }

    [Fact]
    public async Task CancelRequest_Ok_RefreshesContacts()
    {
        Harness h = new() { Relationship = (ContactRelationshipKind.PendingOutgoing, s_request) };
        await h.OpenAsync();

        await h.Vm.Colleagues[0].CancelRequestCommand.ExecuteAsync(null);

        _ = await h.Session.Contacts.Received(1).CancelFriendRequestAsync(s_request, Arg.Any<CancellationToken>());
        Assert.Equal(1, h.RefreshCalls);
    }

    [Fact]
    public async Task StartChat_InvokesStartDirectChatWithTheMemberId()
    {
        Harness h = new();
        await h.OpenAsync();

        await h.Vm.Colleagues.Single(c => c.MemberId == s_tung).StartChatCommand.ExecuteAsync(null);

        Assert.Equal([s_tung], h.Started);
    }
}
