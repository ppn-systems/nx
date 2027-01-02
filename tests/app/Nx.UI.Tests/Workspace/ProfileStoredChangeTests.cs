// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Xunit;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Tests.Workspace;

/// <summary>A profile change the server stored is never undone by a later one, whatever the dialog did meanwhile.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ProfileStoredChangeTests
{
    private static readonly Guid s_oldPicture = Guid.Parse("01930000-0000-7000-8000-00000000b801");
    private static readonly Guid s_newPicture = Guid.Parse("01930000-0000-7000-8000-00000000b802");

    [SingleThreadTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UploadThenEditThenSave_SendsTheNewPicture(bool cover, bool savedBeforeTheAnswer)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        Task upload = (cover ? vm.Changes.UploadCoverCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null);
        vm.BeginEditCommand.Execute(null);
        vm.Form.EditDisplayName = "Renamed";

        Task save = Task.CompletedTask;
        if (savedBeforeTheAnswer)
        {
            save = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        }

        await server.AnswerNextAsync().ConfigureAwait(true);
        await upload.ConfigureAwait(true);
        if (!savedBeforeTheAnswer)
        {
            Assert.Equal("Renamed", vm.Form.EditDisplayName);
            save = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        }

        await server.AnswerNextAsync().ConfigureAwait(true);
        await save.ConfigureAwait(true);

        Assert.Equal("Renamed", server.Stored.DisplayName);
        Assert.Equal(s_newPicture, cover ? server.Stored.CoverObjectId : server.Stored.AvatarObjectId);
        Assert.Equal("Renamed", vm.Card.DisplayName);
        Assert.NotNull(cover ? vm.Card.CoverBytes : vm.Card.AvatarBytes);
    }

    [SingleThreadTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveThenCancelThenUpload_KeepsTheSavedName(bool cover, bool uploadedBeforeTheAnswer)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        vm.Form.EditDisplayName = "Renamed";
        Task save = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        vm.CancelEditCommand.Execute(null);

        Task upload = Task.CompletedTask;
        if (uploadedBeforeTheAnswer)
        {
            upload = (cover ? vm.Changes.UploadCoverCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null);
        }

        await server.AnswerNextAsync().ConfigureAwait(true);
        await save.ConfigureAwait(true);
        if (!uploadedBeforeTheAnswer)
        {
            Assert.Equal("Renamed", vm.Card.DisplayName);
            upload = (cover ? vm.Changes.UploadCoverCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null);
        }

        await server.AnswerNextAsync().ConfigureAwait(true);
        await upload.ConfigureAwait(true);

        Assert.Equal("Renamed", server.Stored.DisplayName);
        Assert.Equal(s_newPicture, cover ? server.Stored.CoverObjectId : server.Stored.AvatarObjectId);
        Assert.Equal("Renamed", vm.Card.DisplayName);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosedAndReopenedWhileAChangeIsPending_TheNextSaveKeepsIt(bool upload)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        Task change;
        if (upload)
        {
            change = vm.Changes.UploadAvatarCommand.ExecuteAsync(null);
        }
        else
        {
            vm.BeginEditCommand.Execute(null);
            vm.Form.EditDisplayName = "Renamed";
            change = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        }

        vm.CloseCommand.Execute(null);
        Task reopen = vm.OpenOwnProfileAsync();
        await server.AnswerNextAsync().ConfigureAwait(true);
        await change.ConfigureAwait(true);
        await reopen.ConfigureAwait(true);

        vm.BeginEditCommand.Execute(null);
        vm.Form.EditBioDescription = "Bio";
        Task save = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        await server.AnswerNextAsync().ConfigureAwait(true);
        await save.ConfigureAwait(true);

        Assert.Equal("Bio", server.Stored.BioDescription);
        Assert.Equal(upload ? "Me" : "Renamed", server.Stored.DisplayName);
        Assert.Equal(upload ? s_newPicture : s_oldPicture, server.Stored.AvatarObjectId);
    }

    [SingleThreadFact]
    public async Task AnAccountChange_DropsTheFailuresOfTheLastAccount()
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        Task first = vm.Changes.UploadAvatarCommand.ExecuteAsync(null);
        vm.CloseCommand.Execute(null);
        await server.AnswerNextAsync(OpStatus.Forbidden).ConfigureAwait(true);
        await first.ConfigureAwait(true);
        Assert.True(vm.LateNotice.HasText);
        await vm.OpenOwnProfileAsync().ConfigureAwait(true);
        Task second = vm.Changes.UploadAvatarCommand.ExecuteAsync(null);

        vm.LeaveAccount();
        await server.AnswerNextAsync(OpStatus.Forbidden).ConfigureAwait(true);
        await second.ConfigureAwait(true);

        Assert.False(vm.LateNotice.HasText);
        Assert.False(vm.Notice.HasText);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUploadPastTheStorageLimit_SaysTheOrganizationIsFull(bool cover)
    {
        LocalizationService loc = new();
        IWorkspaceSession session = TestSessions.Substitute();
        ServerAccountDescriptor account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;
        FakeFilePickerService picker = new();
        picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
        _ = session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs((OpStatus.Ok, new MemberProfileModel { MemberId = account.MemberId, DisplayName = "Me" }));
        _ = session.Profile.UploadProfileImageAsync(default, default!).ReturnsForAnyArgs(Task.FromResult((OpStatus.Conflict, Guid.Empty)));
        ProfileDialogViewModel vm = new(loc, picker, () => session.Profile, () => account);
        await vm.OpenOwnProfileAsync().ConfigureAwait(true);

        await (cover ? vm.Changes.UploadCoverCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(loc.DeliveryFailureStorageFull, vm.Notice.Text);
    }

    // Stores a change when it answers it, one answer at a time, as the test releases them.
    private sealed class Server
    {
        private readonly Queue<TaskCompletionSource<OpStatus>> _pending = new();

        public required MemberProfileModel Stored { get; set; }

        public required ProfileDialogViewModel Dialog { get; init; }

        public static async Task<Server> StartAsync()
        {
            IWorkspaceSession session = TestSessions.Substitute();
            ServerAccountDescriptor account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;
            FakeFilePickerService picker = new();
            for (int i = 0; i < 4; i++)
            {
                picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
            }

            Server server = new()
            {
                Dialog = new ProfileDialogViewModel(new LocalizationService(), picker, () => session.Profile, () => account),
                Stored = new MemberProfileModel { MemberId = account.MemberId, DisplayName = "Me", AvatarObjectId = s_oldPicture, CoverObjectId = s_oldPicture },
            };
            _ = session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)server.Stored)));
            _ = session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)server.Stored)));
            _ = session.Profile.UploadProfileImageAsync(default, default!).ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, s_newPicture)));
            _ = session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
                .ReturnsForAnyArgs(call => server.UpdateAsync(server.Stored with
                {
                    DisplayName = call.ArgAt<string>(0),
                    BioDescription = call.ArgAt<string>(1),
                    Gender = call.ArgAt<MemberGender>(2),
                    PhoneNumber = call.ArgAt<string>(6),
                    AvatarObjectId = call.ArgAt<Guid>(7),
                    CoverObjectId = call.ArgAt<Guid>(8),
                }));
            await server.Dialog.OpenOwnProfileAsync().ConfigureAwait(true);
            return server;
        }

        // A queued change is only sent once the one before it was answered, a moment later.
        public async Task AnswerNextAsync(OpStatus status = OpStatus.Ok)
        {
            for (int i = 0; i < 500 && _pending.Count == 0; i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
            }

            _pending.Dequeue().SetResult(status);
        }

        private async Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateAsync(MemberProfileModel wanted)
        {
            TaskCompletionSource<OpStatus> answer = new();
            _pending.Enqueue(answer);
            OpStatus status = await answer.Task.ConfigureAwait(true);
            if (status != OpStatus.Ok)
            {
                return (status, null);
            }

            this.Stored = wanted;
            return (status, wanted);
        }
    }
}
