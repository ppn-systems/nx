// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

public sealed class ChannelAccountServiceFacebookDisconnectTests
{
    private readonly FacebookPageHarness _h = new();

    [Fact]
    public async Task Disconnect_FacebookAccount_DisablesWipesMaterialKeepsUidAndQueuesNoConnectorCommand()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(FacebookPageHarness.Manager(), id).ConfigureAwait(true));

        ChannelAccountRecord account = (await this._h.Store.GetChannelAccountAsync(FacebookPageHarness.OrganizationA, id).ConfigureAwait(true))!;
        Assert.Equal(ChannelAccountState.Disabled, account.State);
        Assert.Equal("disconnected", account.StateReason);
        Assert.Equal(FacebookPageHarness.PageId, account.ExternalAccountUid);
        Assert.Null(await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, id).ConfigureAwait(true));
        Assert.Empty(this._h.Store.Commands);
        Assert.Equal(AuditAction.ChannelAccountDisconnected, this._h.Store.Audits[^1].Action);
    }

    [Fact]
    public async Task Disconnect_Twice_SecondIsOkAndWritesNoSecondAudit()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(FacebookPageHarness.Manager(), id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(FacebookPageHarness.Manager(), id).ConfigureAwait(true));

        _ = Assert.Single(this._h.Store.Audits, static a => a.Action == AuditAction.ChannelAccountDisconnected);
    }

    [Fact]
    public async Task Disconnect_AccountOfAnotherOrganization_IsNotFound()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.DisconnectChannelAccountAsync(FacebookPageHarness.ManagerOfB(), id).ConfigureAwait(true));

        Assert.Equal(ChannelAccountState.Active, (await this._h.Store.GetChannelAccountAsync(FacebookPageHarness.OrganizationA, id).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task Disconnect_WithoutManagePermission_IsForbidden()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        OpStatus status = await service
            .DisconnectChannelAccountAsync(FacebookPageHarness.Ctx(FacebookPageHarness.OrganizationA, FacebookPageHarness.AgentA, Permissions.OmnichannelConversationRead), id)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.NotNull(await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reconnect_FacebookAccount_IsInvalidAndQueuesNoCommand()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.ReconnectChannelAccountAsync(FacebookPageHarness.Manager(), id).ConfigureAwait(true));

        Assert.Empty(this._h.Store.Commands);
    }

    [Fact]
    public async Task Disconnect_ZaloAccount_StillQueuesTheConnectorCommand()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Guid zaloId = Guid.Parse("01930000-0000-7000-8000-00000000a202");
        this._h.Store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = FacebookPageHarness.OrganizationA,
            Id = zaloId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = FacebookPageHarness.ManagerA,
        });

        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(FacebookPageHarness.Manager(), zaloId).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(this._h.Store.Commands);
        Assert.Equal(ConnectorCommandKind.DisconnectAccount, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
    }

    [Fact]
    public async Task StartQrLogin_OnFacebookAccount_ReturnsNotFoundAndQueuesNothing()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);

        StartQrLoginResult result = await service.StartQrLoginAsync(FacebookPageHarness.Manager(), ChannelKind.FacebookPage, id).ConfigureAwait(true);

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
            OrganizationId = FacebookPageHarness.OrganizationA,
            Id = zaloId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = FacebookPageHarness.ManagerA,
        });

        StartQrLoginResult result = await service.StartQrLoginAsync(FacebookPageHarness.Manager(), ChannelKind.ZaloPersonal, zaloId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(this._h.Store.Commands);
        Assert.Equal(ConnectorCommandKind.BeginLogin, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
    }

    [Fact]
    public async Task ConnectAfterDisconnect_ReactivatesTheSameAccount()
    {
        (OmnichannelService service, Guid id) = await this.ConnectedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.DisconnectChannelAccountAsync(FacebookPageHarness.Manager(), id).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, FacebookPageHarness.PageName, "EAAFAKE.again").ConfigureAwait(true));

        ChannelAccountRecord account = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal(id, account.Id);
        Assert.Equal(ChannelAccountState.Active, account.State);
        Assert.Equal(string.Empty, account.StateReason);
        Assert.NotNull(await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, id).ConfigureAwait(true));
    }

    private async Task<(OmnichannelService Service, Guid Id)> ConnectedAsync()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(false);
        OpStatus status = await service
            .ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, FacebookPageHarness.PageName, FacebookPageHarness.Token)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return (service, (await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(false)).Single().Id);
    }
}
