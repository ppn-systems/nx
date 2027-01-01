// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

public sealed class ChannelAccountServiceAccessTokenDisconnectTests
{
    private readonly AccessTokenHarness _h = new();

    [Fact]
    public async Task Disconnect_FacebookAccount_DisablesWipesMaterialKeepsUidAndQueuesNoConnectorCommand()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(AccessTokenHarness.Manager(), id).ConfigureAwait(true));

        ChannelAccountRecord account = (await this._h.Store.GetChannelAccountAsync(AccessTokenHarness.OrganizationA, id).ConfigureAwait(true))!;
        Assert.Equal(ChannelAccountState.Disabled, account.State);
        Assert.Equal("disconnected", account.StateReason);
        Assert.Equal(AccessTokenHarness.PageId, account.ExternalAccountUid);
        Assert.Null(await this._h.Store.GetSessionMaterialAsync(AccessTokenHarness.OrganizationA, id).ConfigureAwait(true));
        Assert.Empty(this._h.Store.Commands);
        Assert.Equal(AuditAction.ChannelAccountDisconnected, this._h.Store.Audits[^1].Action);
    }

    [Fact]
    public async Task Disconnect_Twice_SecondIsOkAndWritesNoSecondAudit()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(AccessTokenHarness.Manager(), id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(AccessTokenHarness.Manager(), id).ConfigureAwait(true));

        _ = Assert.Single(this._h.Store.Audits, static a => a.Action == AuditAction.ChannelAccountDisconnected);
    }

    [Fact]
    public async Task Disconnect_AccountOfAnotherOrganization_IsNotFound()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.DisconnectChannelAccountAsync(AccessTokenHarness.ManagerOfB(), id).ConfigureAwait(true));

        Assert.Equal(ChannelAccountState.Active, (await this._h.Store.GetChannelAccountAsync(AccessTokenHarness.OrganizationA, id).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task Disconnect_WithoutManagePermission_IsForbidden()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        OpStatus status = await service
            .DisconnectChannelAccountAsync(AccessTokenHarness.Ctx(AccessTokenHarness.OrganizationA, AccessTokenHarness.AgentA, Permissions.OmnichannelConversationRead), id)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.NotNull(await this._h.Store.GetSessionMaterialAsync(AccessTokenHarness.OrganizationA, id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reconnect_FacebookAccount_IsInvalidAndQueuesNoCommand()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.ReconnectChannelAccountAsync(AccessTokenHarness.Manager(), id).ConfigureAwait(true));

        Assert.Empty(this._h.Store.Commands);
    }

    [Fact]
    public async Task Disconnect_ZaloAccount_StillQueuesTheConnectorCommand()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Guid zaloId = Guid.Parse("01930000-0000-7000-8000-00000000a202");
        this._h.Store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = AccessTokenHarness.OrganizationA,
            Id = zaloId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = AccessTokenHarness.ManagerA,
        });

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(AccessTokenHarness.Manager(), zaloId).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(this._h.Store.Commands);
        Assert.Equal(ConnectorCommandKind.DisconnectAccount, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
    }

    [Fact]
    public async Task StartQrLogin_OnFacebookAccount_ReturnsNotFoundAndQueuesNothing()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        StartQrLoginResult result = await service.StartQrLoginAsync(AccessTokenHarness.Manager(), ChannelKind.FacebookPage, id, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(this._h.Store.Commands);
    }

    [Fact]
    public async Task StartQrLogin_OnZaloAccount_QueuesOneStartQrLoginCommand()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Guid zaloId = Guid.Parse("01930000-0000-7000-8000-00000000a203");
        this._h.Store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = AccessTokenHarness.OrganizationA,
            Id = zaloId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = AccessTokenHarness.ManagerA,
        });

        StartQrLoginResult result = await service.StartQrLoginAsync(AccessTokenHarness.Manager(), ChannelKind.ZaloPersonal, zaloId, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(this._h.Store.Commands);
        Assert.Equal(ConnectorCommandKind.BeginLogin, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
    }

    [Fact]
    public async Task ConnectAfterDisconnect_ReactivatesTheSameAccount()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(AccessTokenHarness.Manager(), id).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.ConnectAccessTokenAccountAsync(AccessTokenHarness.Manager(), ChannelKind.FacebookPage, Guid.Empty, AccessTokenHarness.PageId, AccessTokenHarness.PageName, "EAAFAKE.again").ConfigureAwait(true));

        ChannelAccountRecord account = Assert.Single(await this._h.Store.ListChannelAccountsAsync(AccessTokenHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal(id, account.Id);
        Assert.Equal(ChannelAccountState.Active, account.State);
        Assert.Equal(string.Empty, account.StateReason);
        Assert.NotNull(await this._h.Store.GetSessionMaterialAsync(AccessTokenHarness.OrganizationA, id).ConfigureAwait(true));
    }

    private async Task<(OmnichannelService Service, Guid Id)> ConnectedAsync()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(false);
        OpStatus status = await service
            .ConnectAccessTokenAccountAsync(AccessTokenHarness.Manager(), ChannelKind.FacebookPage, Guid.Empty, AccessTokenHarness.PageId, AccessTokenHarness.PageName, AccessTokenHarness.Token)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return (service, (await this._h.Store.ListChannelAccountsAsync(AccessTokenHarness.OrganizationA).ConfigureAwait(false)).Single().Id);
    }
}
