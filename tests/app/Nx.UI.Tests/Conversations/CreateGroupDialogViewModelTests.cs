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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CreateGroupDialogViewModelTests
{
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_anna = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    private static readonly Guid s_tung = Guid.Parse("01930000-0000-7000-8000-00000000d003");
    private static readonly Guid s_created = Guid.Parse("01930000-0000-7000-8000-00000000d0ff");
    private static readonly Guid s_avatar = Guid.Parse("01930000-0000-7000-8000-00000000d0a1");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public PickedMediaFile? Picked { get; set; }

        public List<string> Events { get; } = [];

        public List<ConversationRoomItem> Inserted { get; } = [];

        public CreateGroupDialogViewModel Vm { get; }

        public FakeTimeProvider Time { get; } = new();

        public Harness()
        {
            this.Allow("chat.channel.create_public");
            DirectoryStub.Answers(this.Session, [
                    new ConversationMemberItem { MemberId = s_self, DisplayName = "Me" },
                    new ConversationMemberItem { MemberId = s_anna, DisplayName = "Anna" },
                    new ConversationMemberItem { MemberId = s_tung, DisplayName = "Nguyễn Văn Tùng" },
                ], s_self);
            _ = this.Session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<ConversationRoomItem?>(NewCreated()));
            _ = this.Session.RoomManagement.UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, s_avatar));
            _ = this.Session.RoomManagement.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);
            this.Vm = new CreateGroupDialogViewModel(
                this.Session,
                new LocalizationService(),
                () => s_self,
                _ => Task.FromResult(this.Picked),
                room =>
                {
                    this.Events.Add("insert");
                    this.Inserted.Add(room);
                },
                (_, _) =>
                {
                    this.Events.Add(this.Vm!.IsOpen ? "open-while-still-open" : "open");
                    return Task.CompletedTask;
                },
                static _ => Task.CompletedTask,
                this.Time);
            this.Vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CreateGroupDialogViewModel.IsOpen) && !this.Vm.IsOpen)
                {
                    this.Events.Add("closed");
                }
            };
        }

        public Task OpenAsync() => this.Vm.OpenCommand.ExecuteAsync(null);

        public void Allow(params string[] nodes)
            => _ = this.Session.Account.Returns(s_account with { EffectivePermissions = new HashSet<string>(nodes) });
    }

    private static readonly ServerAccountDescriptor s_account = new FakeWorkspaceSession().Account;

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Confirm_SendsPrivateUnlessThePublicChoiceIsOn(bool choosePublic, bool expectedPrivate)
    {
        Harness h = new();
        await h.OpenAsync();
        Assert.True(h.Vm.CanCreatePublic);
        Assert.False(h.Vm.IsPublic);
        h.Vm.IsPublic = choosePublic;
        h.Vm.Name = "Team";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomDirectory.Received(1).CreateChannelAsync(
            "Team",
            string.Empty,
            expectedPrivate,
            Arg.Any<IReadOnlyList<Guid>?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Open_WithoutTheCreatePermission_HidesTheChoiceAndSendsPrivate()
    {
        Harness h = new();
        h.Allow("chat.channel.create_private");
        await h.OpenAsync();
        Assert.False(h.Vm.CanCreatePublic);
        h.Vm.IsPublic = true;
        h.Vm.Name = "Team";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomDirectory.Received(1).CreateChannelAsync(
            "Team",
            string.Empty,
            true,
            Arg.Any<IReadOnlyList<Guid>?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reopening_ResetsThePublicChoice()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.IsPublic = true;
        h.Vm.CloseCommand.Execute(null);

        await h.OpenAsync();

        Assert.False(h.Vm.IsPublic);
    }

    private static ConversationRoomItem NewCreated() => new()
    {
        RoomId = s_created,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = "created",
    };

    private static PickedMediaFile NewFile() => new()
    {
        FileName = "a.png",
        ContentType = "image/png",
        Data = [4, 5, 6],
    };

    [Fact]
    public async Task Open_ResetsFormAndListsColleaguesWithoutSelf()
    {
        Harness h = new();
        h.Vm.Name = "stale";
        h.Vm.Topic = "stale";
        h.Vm.AvatarBytes = [1];
        h.Vm.MemberSearchQuery = "zzz";

        await h.OpenAsync();

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(string.Empty, h.Vm.Name);
        Assert.Equal(string.Empty, h.Vm.Topic);
        Assert.Null(h.Vm.AvatarBytes);
        Assert.Equal(string.Empty, h.Vm.MemberSearchQuery);
        Assert.Equal(2, h.Vm.Candidates.Count);
        Assert.DoesNotContain(h.Vm.Candidates, c => c.MemberId == s_self);
    }

    [Fact]
    public async Task OpenWithPreselected_SelectsThePeerOnce()
    {
        Harness h = new();

        await h.Vm.OpenWithPreselectedAsync(s_anna, CancellationToken.None);

        Assert.True(h.Vm.Candidates.Single(c => c.MemberId == s_anna).IsSelected);
        Assert.False(h.Vm.Candidates.Single(c => c.MemberId == s_tung).IsSelected);

        await h.OpenAsync();

        Assert.All(h.Vm.Candidates, c => Assert.False(c.IsSelected));
    }

    [Fact]
    public async Task MemberSearchQuery_FiltersCandidatesIgnoringDiacritics()
    {
        Harness h = new();
        await h.OpenAsync();

        h.Vm.MemberSearchQuery = "tung";
        h.Time.Advance(MemberSearch.Debounce);
        await h.Vm.Search.Settled.ConfigureAwait(true);

        Assert.Equal(s_tung, Assert.Single(h.Vm.Candidates).MemberId);
    }

    [Fact]
    public void CanConfirm_TracksNonBlankNameAndRaisesPropertyChanged()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(h.Vm.CanConfirm);

        h.Vm.Name = "Team";

        Assert.True(h.Vm.CanConfirm);
        Assert.Contains(nameof(CreateGroupDialogViewModel.CanConfirm), raised);

        h.Vm.Name = "   ";
        Assert.False(h.Vm.CanConfirm);
    }

    [Fact]
    public async Task Confirm_BlankName_DoesNothing()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Name = "  ";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Empty(h.Events);
        _ = await h.Session.RoomDirectory.DidNotReceive().CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_SendsTrimmedNameTopicPrivateAndSelectedMemberIds()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_tung).IsSelected = true;
        h.Vm.Name = "  Dự án  ";
        h.Vm.Topic = " Q1 ";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomDirectory.Received(1).CreateChannelAsync(
            "Dự án",
            "Q1",
            true,
            Arg.Is<IReadOnlyList<Guid>?>(ids => ids != null && ids.Count == 1 && ids[0] == s_tung),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_WithAvatar_UploadsThenUpdatesProfileAndCarriesAvatarOnTheInsertedRoom()
    {
        PickedMediaFile file = NewFile();
        Harness h = new() { Picked = file };
        await h.OpenAsync();
        await h.Vm.PickAvatarCommand.ExecuteAsync(null);
        h.Vm.Name = "Team";
        h.Vm.Topic = "t";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomManagement.Received(1).UploadRoomAvatarAsync(s_created, file, Arg.Any<CancellationToken>());
        _ = await h.Session.RoomManagement.Received(1).UpdateRoomProfileAsync(s_created, "Team", "t", s_avatar, Arg.Any<CancellationToken>());
        ConversationRoomItem inserted = Assert.Single(h.Inserted);
        Assert.Equal(s_avatar, inserted.AvatarObjectId);
        Assert.Same(file.Data, inserted.AvatarBytes);
    }

    [Fact]
    public async Task Confirm_AvatarUploadFails_SkipsProfileUpdate()
    {
        Harness h = new() { Picked = NewFile() };
        _ = h.Session.RoomManagement.UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Forbidden, Guid.Empty));
        await h.OpenAsync();
        await h.Vm.PickAvatarCommand.ExecuteAsync(null);
        h.Vm.Name = "Team";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomManagement.DidNotReceive().UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal(Guid.Empty, Assert.Single(h.Inserted).AvatarObjectId);
    }

    [Fact]
    public async Task Confirm_CallsInsertThenClosesThenOpensCreatedRoom()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Name = "Team";
        h.Events.Clear();

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(["insert", "closed", "open"], h.Events);
    }

    [Fact]
    public async Task Close_DropsThePickedAvatarFile()
    {
        Harness h = new() { Picked = NewFile() };
        await h.OpenAsync();
        await h.Vm.PickAvatarCommand.ExecuteAsync(null);
        h.Vm.CloseCommand.Execute(null);
        h.Vm.Name = "Team";

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        _ = await h.Session.RoomManagement.DidNotReceive().UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PickAvatar_StoresPreviewBytes()
    {
        PickedMediaFile file = NewFile();
        Harness h = new() { Picked = file };

        await h.Vm.PickAvatarCommand.ExecuteAsync(null);

        Assert.Same(file.Data, h.Vm.AvatarBytes);
    }
}
