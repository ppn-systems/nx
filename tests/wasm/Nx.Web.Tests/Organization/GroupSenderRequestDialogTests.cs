// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.Tests.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class GroupSenderRequestDialogTests
{
    private static readonly Guid s_zalo = Guid.CreateVersion7();
    private static readonly Guid s_facebook = Guid.CreateVersion7();

    private static (IComplianceSocketClient Client, GroupSenderRequestDialog Dialog) NewDialog(OpStatus status = OpStatus.Ok)
    {
        IComplianceSocketClient client = Substitute.For<IComplianceSocketClient>();
        _ = client.CreateGroupSenderRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, status == OpStatus.Ok ? Guid.CreateVersion7() : Guid.Empty)));
        GroupSenderRequestDialog dialog = new(new MemberDialogGate(), () => client);
        dialog.Open(
        [
            ChannelTestSupport.Account("Zalo", ChannelAccountState.Active, id: s_zalo),
            ChannelTestSupport.Account("Page", ChannelAccountState.Active, kind: ChannelKind.FacebookPage, id: s_facebook),
        ]);
        return (client, dialog);
    }

    [Fact]
    public void Open_ListsOnlyGroupCapableAccounts()
    {
        (_, GroupSenderRequestDialog dialog) = NewDialog();

        Assert.True(dialog.IsOpen);
        Assert.Equal(s_zalo, Assert.Single(dialog.Accounts).ChannelAccountId);
        Assert.Equal(s_zalo, dialog.SelectedAccountId);
        Assert.Equal(DataSubjectRequestKind.GroupSenderExport, dialog.Kind);
    }

    [Fact]
    public void Erasure_NeedsMatchingConfirmation()
    {
        (_, GroupSenderRequestDialog dialog) = NewDialog();
        dialog.ProviderUserId = " 90123456789 ";
        dialog.Kind = DataSubjectRequestKind.GroupSenderErasure;

        Assert.False(dialog.CanSubmit);
        dialog.Confirmation = "90123456780";
        Assert.False(dialog.CanSubmit);
        dialog.Confirmation = "90123456789";
        Assert.True(dialog.CanSubmit);

        dialog.Kind = DataSubjectRequestKind.GroupSenderExport;
        dialog.Confirmation = string.Empty;
        Assert.True(dialog.CanSubmit);

        dialog.ProviderUserId = "   ";
        Assert.False(dialog.CanSubmit);
        dialog.ProviderUserId = new string('9', Nx.Contracts.Identity.DataSubjects.C2S.CreateDataSubjectRequest.MaxTargetProviderUserId + 1);
        Assert.False(dialog.CanSubmit);
        dialog.ProviderUserId = "1";
        dialog.SelectedAccountId = Guid.Empty;
        Assert.False(dialog.CanSubmit);
    }

    [Fact]
    public async Task Confirm_SendsGroupKindWithTrimmedId()
    {
        (IComplianceSocketClient client, GroupSenderRequestDialog dialog) = NewDialog();
        dialog.ProviderUserId = "  90123456789  ";
        dialog.Kind = DataSubjectRequestKind.GroupSenderErasure;
        dialog.Confirmation = " 90123456789 ";

        Assert.True(await dialog.ConfirmAsync());

        _ = await client.Received(1).CreateGroupSenderRequestAsync(DataSubjectRequestKind.GroupSenderErasure, s_zalo, "90123456789", "90123456789", Arg.Any<CancellationToken>());
        _ = await client.DidNotReceiveWithAnyArgs().CreateDataSubjectRequestAsync(default, default, default, default!, default);
    }

    [Fact]
    public async Task Confirm_Export_SendsNoConfirmation()
    {
        (IComplianceSocketClient client, GroupSenderRequestDialog dialog) = NewDialog();
        dialog.ProviderUserId = "90123456789";
        dialog.Confirmation = "left over text";

        Assert.True(await dialog.ConfirmAsync());

        _ = await client.Received(1).CreateGroupSenderRequestAsync(DataSubjectRequestKind.GroupSenderExport, s_zalo, "90123456789", string.Empty, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_Success_ClearsProviderIdAndConfirmation()
    {
        (_, GroupSenderRequestDialog dialog) = NewDialog();
        dialog.ProviderUserId = "90123456789";
        dialog.Kind = DataSubjectRequestKind.GroupSenderErasure;
        dialog.Confirmation = "90123456789";

        Assert.True(await dialog.ConfirmAsync());

        Assert.False(dialog.IsOpen);
        Assert.Equal(string.Empty, dialog.ProviderUserId);
        Assert.Equal(string.Empty, dialog.Confirmation);
        Assert.Null(dialog.ErrorKey);
    }

    [Fact]
    public async Task Close_ClearsProviderIdAndConfirmation()
    {
        (_, GroupSenderRequestDialog dialog) = NewDialog();
        dialog.ProviderUserId = "90123456789";
        dialog.Confirmation = "90123456789";

        dialog.Close();

        Assert.False(dialog.IsOpen);
        Assert.Equal(string.Empty, dialog.ProviderUserId);
        Assert.Equal(string.Empty, dialog.Confirmation);
        Assert.False(await dialog.ConfirmAsync());
    }

    [Fact]
    public async Task Confirm_Conflict_UsesLegalHoldKey()
    {
        (_, GroupSenderRequestDialog dialog) = NewDialog(OpStatus.Conflict);
        dialog.ProviderUserId = "90123456789";
        dialog.Kind = DataSubjectRequestKind.GroupSenderErasure;
        dialog.Confirmation = "90123456789";

        Assert.False(await dialog.ConfirmAsync());

        Assert.Equal("Dsr_Erase_Blocked_LegalHold", dialog.ErrorKey);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public async Task Confirm_NotFoundAndTransportFailure_KeepDialogOpenWithErrorKeys()
    {
        (_, GroupSenderRequestDialog notFound) = NewDialog(OpStatus.NotFound);
        notFound.ProviderUserId = "nobody";
        Assert.False(await notFound.ConfirmAsync());
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.NotFound), notFound.ErrorKey);
        Assert.True(notFound.IsOpen);

        IComplianceSocketClient client = Substitute.For<IComplianceSocketClient>();
        _ = client.CreateGroupSenderRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<(OpStatus, Guid)>>(_ => throw new HttpRequestException("down"));
        GroupSenderRequestDialog down = new(new MemberDialogGate(), () => client);
        down.Open([ChannelTestSupport.Account("Zalo", ChannelAccountState.Active, id: s_zalo)]);
        down.ProviderUserId = "90123456789";
        Assert.False(await down.ConfirmAsync());
        Assert.Equal(ScreenErrors.Network, down.ErrorKey);
    }
}
