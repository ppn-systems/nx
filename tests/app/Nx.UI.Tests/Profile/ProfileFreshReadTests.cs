// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>A change of the own profile is built on what the server holds now, not on what the dialog was opened with.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ProfileFreshReadTests
{
    private static readonly Guid s_oldPicture = Guid.Parse("01930000-0000-7000-8000-00000000f301");
    private static readonly Guid s_elsewhere = Guid.Parse("01930000-0000-7000-8000-00000000f302");
    private static readonly Guid s_uploaded = Guid.Parse("01930000-0000-7000-8000-00000000f303");

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APictureChangedElsewhere_StaysWhenANameIsSaved(bool cover)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        server.Stored = cover ? server.Stored with { CoverObjectId = s_elsewhere } : server.Stored with { AvatarObjectId = s_elsewhere };
        vm.Form.EditDisplayName = "Typed";

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        // The old picture is gone on the server, which refuses a change that still names it.
        Assert.False(vm.Notice.HasText);
        Assert.False(vm.IsEditing);
        Assert.Equal("Typed", server.Stored.DisplayName);
        Assert.Equal(cover ? s_oldPicture : s_elsewhere, server.Stored.AvatarObjectId);
        Assert.Equal(cover ? s_elsewhere : s_oldPicture, server.Stored.CoverObjectId);
        Assert.Equal(server.Stored.AvatarObjectId, vm.Card.AvatarObjectId);
        Assert.Equal(server.Stored.CoverObjectId, vm.Card.CoverObjectId);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANameChangedElsewhere_StaysWhenAPictureIsUploaded(bool cover)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        server.Stored = server.Stored with { DisplayName = "Elsewhere" };

        await (cover ? vm.Changes.UploadCoverCommand : vm.Changes.UploadAvatarCommand).ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("Elsewhere", server.Stored.DisplayName);
        Assert.Equal(s_uploaded, cover ? server.Stored.CoverObjectId : server.Stored.AvatarObjectId);
        Assert.Equal("Elsewhere", vm.Card.DisplayName);
        Assert.Equal("Elsewhere", server.Announced?.DisplayName);
    }

    [SingleThreadFact]
    public async Task ABioChangedElsewhere_AndANameTypedHere_BothStay()
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        server.Stored = server.Stored with { BioDescription = "Elsewhere" };
        vm.Form.EditDisplayName = "Typed";

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(("Typed", "Elsewhere"), (server.Stored.DisplayName, server.Stored.BioDescription));
        Assert.Equal("Elsewhere", vm.Card.BioDescription);
    }

    [SingleThreadFact]
    public async Task AGenderAndBirthdayChangedElsewhere_AndANameTypedHere_AllStay()
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        server.Stored = server.Stored with { Gender = MemberGender.Female, BirthDay = 3, BirthMonth = 4, BirthYear = 1991 };
        vm.Form.EditDisplayName = "Typed";

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(
            ("Typed", MemberGender.Female, (byte)3, (byte)4, (short)1991),
            (server.Stored.DisplayName, server.Stored.Gender, server.Stored.BirthDay, server.Stored.BirthMonth, server.Stored.BirthYear));
        Assert.Equal((MemberGender.Female, "03/04/1991"), (vm.Card.Gender, vm.Card.BirthdayText));
    }

    [SingleThreadFact]
    public async Task AFieldChangedOnBothSides_StoresTheTypedOne()
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        server.Stored = server.Stored with { DisplayName = "Elsewhere", PhoneNumber = "111" };
        vm.Form.EditDisplayName = "Typed";

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(("Typed", "111"), (server.Stored.DisplayName, server.Stored.PhoneNumber));
    }

    [SingleThreadTheory]
    [InlineData(OpStatus.Unavailable, false)]
    [InlineData(OpStatus.Forbidden, false)]
    [InlineData(OpStatus.Fault, true)]
    public async Task AReadThatFails_SendsNothingAndKeepsTheTypedText(OpStatus status, bool thrown)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        vm.Form.EditDisplayName = "Typed";
        if (thrown)
        {
            _ = server.Session.Profile.ReadOwnProfileAsync().ThrowsAsyncForAnyArgs(new TimeoutException());
        }
        else
        {
            _ = server.Session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs((status, null));
        }

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(0, server.Updates);
        Assert.True(vm.IsEditing);
        Assert.False(vm.IsBusy);
        Assert.False(vm.HasStatusBanner);
        Assert.Equal("Typed", vm.Form.EditDisplayName);
        Assert.Equal(status == OpStatus.Forbidden ? vm.L.OmnichannelErrorNoPermission : vm.L.ActionFailedNotice, vm.Notice.Text);
    }

    [SingleThreadTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnAccountThatGoesDuringTheRead_SendsNothing(bool switched, bool upload)
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        TaskCompletionSource<(OpStatus, MemberProfileModel?)> read = new();
        _ = server.Session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs(read.Task);
        Task change;
        if (upload)
        {
            change = vm.Changes.UploadAvatarCommand.ExecuteAsync(null);
        }
        else
        {
            vm.BeginEditCommand.Execute(null);
            vm.Form.EditDisplayName = "Typed";
            change = vm.Changes.SaveEditCommand.ExecuteAsync(null);
        }

        Assert.False(change.IsCompleted);
        if (switched)
        {
            server.Account = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account with { ScopeKey = "cccccccccccccccc" };
            vm.LeaveAccount();
        }
        else
        {
            vm.ForgetAccount(server.Account.ScopeKey);
        }

        read.SetResult((OpStatus.Ok, server.Stored));
        await change.ConfigureAwait(true);

        Assert.Equal(0, server.Updates);
        Assert.False(vm.HasStatusBanner);
        Assert.False(vm.Notice.HasText);
        Assert.False(vm.LateNotice.HasText);
    }

    [SingleThreadFact]
    public async Task ASave_DownloadsNoPictureBeforeItIsSent()
    {
        Server server = await Server.StartAsync().ConfigureAwait(true);
        ProfileDialogViewModel vm = server.Dialog;
        vm.BeginEditCommand.Execute(null);
        vm.Form.EditDisplayName = "Typed";
        server.Session.Profile.ClearReceivedCalls();

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        // GetMemberProfileAsync downloads both pictures; the read before a change is the one that does not.
        Assert.Equal(
            [nameof(IProfileWorkspaceSession.ReadOwnProfileAsync), nameof(IProfileWorkspaceSession.UpdateOwnProfileAsync)],
            server.Session.Profile.ReceivedCalls().Select(static c => c.GetMethodInfo().Name));
    }

    // Holds one member's profile and refuses a picture that is neither the current one nor the one just uploaded.
    private sealed class Server
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public ServerAccountDescriptor Account { get; set; } = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions).Account;

        public MemberProfileModel Stored { get; set; } = null!;

        public required ProfileDialogViewModel Dialog { get; set; }

        public MemberProfileModel? Announced { get; private set; }

        public int Updates { get; private set; }

        public static async Task<Server> StartAsync()
        {
            FakeFilePickerService picker = new();
            picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
            Server server = new() { Dialog = null! };
            server.Dialog = new ProfileDialogViewModel(
                new LocalizationService(), picker, () => server.Session.Profile, () => server.Account, p => server.Announced = p);
            server.Stored = new MemberProfileModel
            {
                MemberId = server.Account.MemberId,
                DisplayName = "Me",
                AvatarObjectId = s_oldPicture,
                CoverObjectId = s_oldPicture,
            };
            _ = server.Session.Profile.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)server.Stored)));
            _ = server.Session.Profile.ReadOwnProfileAsync().ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, (MemberProfileModel?)server.Stored)));
            _ = server.Session.Profile.UploadProfileImageAsync(default, default!).ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, s_uploaded)));
            _ = server.Session.Profile.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
                .ReturnsForAnyArgs(call =>
                {
                    server.Updates++;
                    Guid avatar = call.ArgAt<Guid>(7);
                    Guid cover = call.ArgAt<Guid>(8);
                    if ((avatar != server.Stored.AvatarObjectId && avatar != s_uploaded)
                        || (cover != server.Stored.CoverObjectId && cover != s_uploaded))
                    {
                        return Task.FromResult((OpStatus.Invalid, (MemberProfileModel?)null));
                    }

                    server.Stored = server.Stored with
                    {
                        DisplayName = call.ArgAt<string>(0),
                        BioDescription = call.ArgAt<string>(1),
                        Gender = call.ArgAt<MemberGender>(2),
                        BirthDay = call.ArgAt<byte>(3),
                        BirthMonth = call.ArgAt<byte>(4),
                        BirthYear = call.ArgAt<short>(5),
                        PhoneNumber = call.ArgAt<string>(6),
                        AvatarObjectId = avatar,
                        CoverObjectId = cover,
                    };
                    return Task.FromResult((OpStatus.Ok, (MemberProfileModel?)server.Stored));
                });
            await server.Dialog.OpenOwnProfileAsync().ConfigureAwait(true);
            return server;
        }
    }
}
