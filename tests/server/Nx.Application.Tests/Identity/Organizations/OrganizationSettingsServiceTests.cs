// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using NSubstitute;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Realtime;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Application.Identity.Organizations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Organizations;

public sealed class OrganizationSettingsServiceTests
{
    private readonly OrganizationUnitHarness _h = new();
    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly MemberId _adminA = MemberId.NewVersion7();
    private readonly MemberId _adminB = MemberId.NewVersion7();
    private readonly IOrganizationRealtimeNotifier _realtime = Substitute.For<IOrganizationRealtimeNotifier>();
    private readonly OrganizationSettingsService _service;

    public OrganizationSettingsServiceTests()
    {
        this._h.SeedMember(this._organizationA, this._adminA, "Admin A", OrganizationRole.Admin);
        this._h.SeedMember(this._organizationB, this._adminB, "Admin B", OrganizationRole.Admin);
        this._service = new OrganizationSettingsService(this._h.Identity, this._realtime, this._h.Time, this._h.Identity, Substitute.For<IOpenSessionConnections>());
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

    [Fact]
    public async Task Rename_TrimsStoresAndPublishesToTheCallersOrganizationOnly()
    {
        OpStatus status = await this._service.RenameAsync(this.AdminA, "  Trường Lê Lợi  ");

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal("Trường Lê Lợi", (await this.RecordAsync(this._organizationA)).Name);
        Assert.NotEqual("Trường Lê Lợi", (await this.RecordAsync(this._organizationB)).Name);
        await this._realtime.Received(1).PublishProfileChangedAsync(
            this._organizationA, Arg.Is<OrganizationProfile>(p => p.Name == "Trường Lê Lợi"), Arg.Any<CancellationToken>());
        _ = Assert.Single(this._realtime.ReceivedCalls());
    }

    [Fact]
    public async Task Rename_WritesAnAuditRowWithoutTheName_AndNoneWhenTheNameIsTheSame()
    {
        _ = await this._service.RenameAsync(this.AdminA, "Trường Lê Lợi");
        _ = await this._service.RenameAsync(this.AdminA, "Trường Lê Lợi");

        AuditLogEntry row = Assert.Single(this.Audits(AuditAction.OrganizationRenamed));
        Assert.Equal(this._organizationA, row.OrganizationId);
        Assert.Equal(this._adminA, row.ActorMemberId);
        Assert.Null(row.DetailJson);
        Assert.Null(row.TargetId);
        _ = Assert.Single(this._realtime.ReceivedCalls());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Tr\u0001ường")]
    [InlineData("Trường\nLê Lợi")]
    [InlineData("Trường \u202Eiợ")]
    [InlineData("Trường\u2028Lê Lợi")]
    [InlineData("Trường\u2029Lê Lợi")]
    [InlineData("\u200B")]
    [InlineData("\u0301\u0302")]
    public async Task Rename_UnusableName_IsInvalid_AndChangesNothing(string name)
        => await this.AssertRefusedRenameAsync(this.AdminA, name, OpStatus.Invalid);

    [Theory]
    [InlineData("Tru\u031Bo\u031B\u0300ng Le\u0302 Lo\u031B\u0323i")]
    [InlineData("Trường 🏫")]
    public async Task Rename_DecomposedVietnameseOrASymbol_IsAccepted(string name)
        => Assert.Equal(OpStatus.Ok, await this._service.RenameAsync(this.AdminA, name));

    [Fact]
    public async Task Rename_OfMoreThan120Characters_IsInvalid_And120IsAccepted()
    {
        await this.AssertRefusedRenameAsync(this.AdminA, new string('a', 121), OpStatus.Invalid);

        Assert.Equal(OpStatus.Ok, await this._service.RenameAsync(this.AdminA, new string('a', 120)));
    }

    [Fact]
    public async Task Rename_AndSetLogo_WithoutSettingsManage_AreForbidden()
    {
        RequestContext ctx = OrganizationUnitHarness.ContextWithPermissions(
            this._organizationA, this._adminA, Permissions.OrganizationMemberUpdate, Permissions.OrganizationRoleManage);

        await this.AssertRefusedRenameAsync(ctx, "Trường khác", OpStatus.Forbidden);
        Assert.Equal(OpStatus.Forbidden, await this._service.SetLogoAsync(ctx, StorageObjectId.NewVersion7()));
        Assert.Null((await this.RecordAsync(this._organizationA)).LogoObjectId);
        Assert.Empty(this._realtime.ReceivedCalls());
    }

    [Fact]
    public async Task SetLogo_SetsReplacesAndRemoves_EachAuditedAndPublished()
    {
        StorageObjectId first = StorageObjectId.NewVersion7();
        StorageObjectId second = StorageObjectId.NewVersion7();

        Assert.Equal(OpStatus.Ok, await this._service.SetLogoAsync(this.AdminA, first));
        Assert.Equal(OpStatus.Ok, await this._service.SetLogoAsync(this.AdminA, second));
        Assert.Equal(second, (await this.RecordAsync(this._organizationA)).LogoObjectId);
        Assert.Equal(OpStatus.Ok, await this._service.SetLogoAsync(this.AdminA, null));
        Assert.Null((await this.RecordAsync(this._organizationA)).LogoObjectId);

        Assert.Equal(3, this.Audits(AuditAction.OrganizationLogoChanged).Count());
        Assert.Equal(3, this._realtime.ReceivedCalls().Count());
    }

    [Fact]
    public async Task Bootstrap_AfterARename_KeepsTheName()
    {
        ServerBootstrapService bootstrap = new(this._h.Identity, this._h.Identity, this._h.Identity, this._h.Identity, this._h.Time);
        BootstrapOrganizationCommand command = new()
        {
            OrganizationSlug = "le-loi",
            OrganizationName = "Tên lúc cài đặt",
            OwnerEmail = "owner@leloi.example",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        };
        (OrganizationId organization, MemberId owner) = await bootstrap.BootstrapAsync(command).ConfigureAwait(true);
        Assert.Equal("Tên lúc cài đặt", (await this.RecordAsync(organization).ConfigureAwait(true)).Name);
        _ = await this._service.RenameAsync(OrganizationUnitHarness.ContextFor(organization, owner, OrganizationRole.Owner), "Trường Lê Lợi").ConfigureAwait(true);

        _ = await bootstrap.BootstrapAsync(command).ConfigureAwait(true);

        Assert.Equal("Trường Lê Lợi", (await this.RecordAsync(organization).ConfigureAwait(true)).Name);
    }

    private async Task AssertRefusedRenameAsync(RequestContext context, string name, OpStatus expected)
    {
        string before = (await this.RecordAsync(this._organizationA).ConfigureAwait(true)).Name;

        Assert.Equal(expected, await this._service.RenameAsync(context, name).ConfigureAwait(true));

        Assert.Equal(before, (await this.RecordAsync(this._organizationA).ConfigureAwait(true)).Name);
        Assert.Empty(this.Audits(AuditAction.OrganizationRenamed));
    }

    private async Task<OrganizationRecord> RecordAsync(OrganizationId organizationId)
        => (await this._h.Identity.GetOrganizationAsync(organizationId).ConfigureAwait(true))!;

    private IEnumerable<AuditLogEntry> Audits(AuditAction action)
        => this._h.Identity.AuditEntriesSnapshot().Where(a => a.Action == action);
}
