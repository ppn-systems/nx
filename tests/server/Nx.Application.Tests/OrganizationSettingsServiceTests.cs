// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using NSubstitute;
using Nx.Abstractions.Realtime;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

public sealed class OrganizationSettingsServiceTests
{
    private readonly OrganizationUnitHarness _h = new();
    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly MemberId _adminA = MemberId.NewVersion7();
    private readonly MemberId _adminB = MemberId.NewVersion7();
    private readonly OrganizationSettingsService _service;

    public OrganizationSettingsServiceTests()
    {
        this._h.SeedMember(this._organizationA, this._adminA, "Admin A", OrganizationRole.Admin);
        this._h.SeedMember(this._organizationB, this._adminB, "Admin B", OrganizationRole.Admin);
        this._service = new OrganizationSettingsService(this._h.Identity, this._h.Time, this._h.Identity, Substitute.For<IOpenSessionConnections>());
    }

    private RequestContext AdminA => OrganizationUnitHarness.ContextFor(this._organizationA, this._adminA, OrganizationRole.Admin);

    private IEnumerable<AuditLogEntry> ChatAudits(OrganizationId organizationId)
        => this._h.Identity.AuditEntriesSnapshot().Where(a => a.OrganizationId == organizationId
            && a.Action is AuditAction.ChatReceiptsEnabled or AuditAction.ChatReceiptsDisabled);

    private async Task<bool> StoredAsync(OrganizationId organizationId)
        => (await this._h.Identity.GetOrganizationAsync(organizationId).ConfigureAwait(true))!.ChatReceiptsEnabled;

    [Fact]
    public async Task Set_WithoutSettingsManage_ReturnsForbidden_AndWritesNothing_AndNoAudit()
    {
        RequestContext ctx = OrganizationUnitHarness.ContextWithPermissions(
            this._organizationA, this._adminA, Permissions.OrganizationMemberUpdate, Permissions.OrganizationRoleManage);

        OpStatus status = await this._service.SetChatReceiptsEnabledAsync(ctx, false);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.True(await this.StoredAsync(this._organizationA));
        Assert.Empty(this.ChatAudits(this._organizationA));
    }

    [Fact]
    public async Task Get_WithoutSettingsManage_ReturnsForbidden()
    {
        RequestContext ctx = OrganizationUnitHarness.ContextWithPermissions(this._organizationA, this._adminA, Permissions.OrganizationMemberUpdate);

        (OpStatus status, bool enabled) = await this._service.GetChatSettingsAsync(ctx);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.False(enabled);
    }

    [Fact]
    public async Task Set_EmptyOrganizationOrMember_ReturnsUnauthorized()
    {
        RequestContext noOrganization = this.AdminA with { OrganizationId = OrganizationId.Empty };
        RequestContext noMember = this.AdminA with { MemberId = MemberId.Empty };

        Assert.Equal(OpStatus.Unauthorized, await this._service.SetChatReceiptsEnabledAsync(noOrganization, false));
        Assert.Equal(OpStatus.Unauthorized, await this._service.SetChatReceiptsEnabledAsync(noMember, false));
        Assert.True(await this.StoredAsync(this._organizationA));
    }

    [Fact]
    public async Task Set_False_StoresFalse_AndWritesOneChatReceiptsDisabledAuditRowWithActorId()
    {
        OpStatus status = await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false);

        Assert.Equal(OpStatus.Ok, status);
        Assert.False(await this.StoredAsync(this._organizationA));
        AuditLogEntry row = Assert.Single(this.ChatAudits(this._organizationA));
        Assert.Equal(AuditAction.ChatReceiptsDisabled, row.Action);
        Assert.Equal(this._adminA, row.ActorMemberId);
    }

    [Fact]
    public async Task Set_True_AfterFalse_WritesOneChatReceiptsEnabledAuditRow()
    {
        _ = await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false);

        OpStatus status = await this._service.SetChatReceiptsEnabledAsync(this.AdminA, true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.StoredAsync(this._organizationA));
        Assert.Equal(1, this.ChatAudits(this._organizationA).Count(a => a.Action == AuditAction.ChatReceiptsEnabled));
    }

    [Fact]
    public async Task Set_SameValueTwice_IsOkBothTimes_AndWritesNoSecondAuditRow()
    {
        Assert.Equal(OpStatus.Ok, await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false));
        Assert.Equal(OpStatus.Ok, await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false));

        _ = Assert.Single(this.ChatAudits(this._organizationA));
    }

    [Fact]
    public async Task Set_UnknownOrganization_ReturnsNotFound()
    {
        OrganizationId unknown = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        RequestContext ctx = OrganizationUnitHarness.ContextFor(unknown, member, OrganizationRole.Owner);

        Assert.Equal(OpStatus.NotFound, await this._service.SetChatReceiptsEnabledAsync(ctx, false));
        Assert.Equal((OpStatus.NotFound, false), await this._service.GetChatSettingsAsync(ctx));
    }

    [Fact]
    public async Task Get_ReturnsStoredValue_DefaultTrueForNewOrganization()
    {
        Assert.Equal((OpStatus.Ok, true), await this._service.GetChatSettingsAsync(this.AdminA));

        _ = await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false);

        Assert.Equal((OpStatus.Ok, false), await this._service.GetChatSettingsAsync(this.AdminA));
    }

    [Fact]
    public async Task Set_ChangesOnlyTheCallersOrganization()
    {
        RequestContext adminB = OrganizationUnitHarness.ContextFor(this._organizationB, this._adminB, OrganizationRole.Admin);

        _ = await this._service.SetChatReceiptsEnabledAsync(adminB, false);

        Assert.False(await this.StoredAsync(this._organizationB));
        Assert.True(await this.StoredAsync(this._organizationA));
        Assert.Empty(this.ChatAudits(this._organizationA));
        _ = Assert.Single(this.ChatAudits(this._organizationB));
    }

    [Fact]
    public async Task AuditRow_HasNoTargetNoDetail_OnlyActorAndAction()
    {
        _ = await this._service.SetChatReceiptsEnabledAsync(this.AdminA, false);

        AuditLogEntry row = Assert.Single(this.ChatAudits(this._organizationA));
        Assert.Null(row.TargetMemberId);
        Assert.Null(row.TargetSessionId);
        Assert.Null(row.TargetId);
        Assert.Null(row.DetailJson);
        Assert.Equal(AuditTargetKind.None, row.TargetKind);
    }
}
