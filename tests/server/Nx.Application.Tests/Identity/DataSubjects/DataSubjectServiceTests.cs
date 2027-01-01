// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class DataSubjectServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Create_Export_WithoutExportPermission_IsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain@ds.vn", "Plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext ctx = await f.ContextForAsync(plain, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus status, Guid id) = await f.Service.CreateAsync(ctx, DataSubjectRequestKind.Export, f.Owner.MemberId.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Equal(Guid.Empty, id);
        Assert.Empty(f.Ds.Requests);
    }

    [Fact]
    public async Task Create_Erasure_WithExportButNotErasePermission_IsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId auditor = await f.AddMemberAsync("aud@ds.vn", "Auditor", SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("t@ds.vn", "Target", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext ctx = await f.ContextForAsync(auditor, SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        Assert.True(ctx.Permissions.HasPermission(Permissions.ComplianceExport));
        Assert.False(ctx.Permissions.HasPermission(Permissions.ComplianceErase));

        (OpStatus status, _) = await f.Service.CreateAsync(ctx, DataSubjectRequestKind.MemberErasure, target.Value, Guid.Empty, "t@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Theory]
    [InlineData((short)199, OpStatus.Forbidden)]
    [InlineData((short)200, OpStatus.Ok)]
    public async Task Create_Erasure_TakesThePermissionAndAnAdministratorsRank(short priority, OpStatus expected)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId holder = await f.AddMemberAsync("h@ds.vn", "Holder", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);
        OrganizationRoleDefinition role = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = f.Owner.OrganizationId,
            Slug = "privacy",
            DisplayName = "Privacy",
            Priority = priority,
            AuthorityTier = EffectivePermissionSet.MapPriorityToAuthorityTier(priority),
            Permissions = [Permissions.ComplianceErase],
            CreatedAt = s_now,
        };
        RequestContext ctx = (await f.ContextForAsync(holder, SystemRoleCatalog.MemberSlug).ConfigureAwait(true)) with
        {
            Permissions = EffectivePermissionSet.FromDefinitions([role]),
        };

        (OpStatus status, _) = await f.Service.CreateAsync(ctx, DataSubjectRequestKind.ContactErasure, Guid.Empty, contact, string.Empty).ConfigureAwait(true);

        Assert.Equal(expected, status);
    }

    [Fact]
    public void ComplianceErase_IsSensitive_AndNotImpliedByWildcards()
    {
        Assert.True(Permissions.IsSensitiveExplicitOnly(Permissions.ComplianceErase));
        Assert.Contains(Permissions.ComplianceErase, (IReadOnlySet<string>)Permissions.AllNodes);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now);
        EffectivePermissionSet member = EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug)]);
        EffectivePermissionSet owner = EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]);
        EffectivePermissionSet admin = EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.AdminSlug)]);
        Assert.False(member.HasPermission(Permissions.ComplianceErase));
        Assert.True(owner.HasPermission(Permissions.ComplianceErase));
        Assert.True(admin.HasPermission(Permissions.ComplianceErase));

        // A role that only grants wildcards never holds it.
        OrganizationRoleDefinition wildcardOnly = roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug) with { Permissions = [Permissions.WildcardAll] };
        Assert.False(EffectivePermissionSet.FromDefinitions([wildcardOnly]).HasPermission(Permissions.ComplianceErase));
    }

    [Fact]
    public async Task Create_Erasure_WrongConfirmation_IsInvalid_AndWritesNothing()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, target.Value, Guid.Empty, "somebody@else.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(f.Ds.Requests);
        Assert.Empty(f.Ds.Audits);
    }

    [Fact]
    public async Task Create_Erasure_CorrectConfirmation_QueuesRow_WithDueDate_AndAuditsTheRequest()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus status, Guid id) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, target.Value, Guid.Empty, "  BOB@ds.vn ").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        DataSubjectRequest row = Assert.Single(f.Ds.Requests);
        Assert.Equal(id, row.Id);
        Assert.Equal(DataSubjectRequestStatus.Queued, row.Status);
        Assert.Equal(s_now.AddDays(15), row.DueAt);
        AuditLogEntry audit = Assert.Single(f.Ds.Audits);
        Assert.Equal(AuditAction.DataSubjectErasureRequested, audit.Action);
        Assert.Equal(f.Owner.MemberId, audit.ActorMemberId);
        Assert.Equal(target, audit.TargetMemberId);
        Assert.Equal(id, audit.TargetId);
        Assert.DoesNotContain("bob", audit.DetailJson!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_ContactErasure_AuditsTheRequest_WithContactAsTarget_AndIdsOnly()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.NewGuid();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);

        (_, Guid id) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactErasure, Guid.Empty, contact, string.Empty).ConfigureAwait(true);

        AuditLogEntry audit = Assert.Single(f.Ds.Audits);
        Assert.Equal(AuditAction.DataSubjectErasureRequested, audit.Action);
        Assert.Equal(AuditTargetKind.OmniContact, audit.TargetKind);
        Assert.Equal(contact, audit.TargetId);
        using JsonDocument doc = JsonDocument.Parse(audit.DetailJson!);
        Assert.Equal((int)DataSubjectRequestKind.ContactErasure, doc.RootElement.GetProperty("kind").GetInt32());
        Assert.Equal(id, doc.RootElement.GetProperty("requestId").GetGuid());
    }

    [Fact]
    public async Task Create_Export_ForErasedMember_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        f.Ds.MarkMemberErased(f.Owner.OrganizationId, target);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(f.Ds.Requests);
    }

    [Fact]
    public async Task Create_Erasure_Self_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, f.Owner.MemberId.Value, Guid.Empty, "owner@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(f.Ds.Requests);
    }

    [Fact]
    public async Task Create_Erasure_LastOwner_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId admin = await f.AddMemberAsync("admin@ds.vn", "Admin", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext adminCtx = await f.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        f.Ds.MarkLastActiveOwner(f.Owner.OrganizationId, f.Owner.MemberId);

        (OpStatus status, _) = await f.Service.CreateAsync(adminCtx, DataSubjectRequestKind.MemberErasure, f.Owner.MemberId.Value, Guid.Empty, "owner@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
    }

    [Fact]
    public async Task Create_Erasure_TargetWithHigherOrEqualPriority_IsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId admin = await f.AddMemberAsync("admin@ds.vn", "Admin", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId admin2 = await f.AddMemberAsync("admin2@ds.vn", "Admin Two", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        // A second owner, so that the refusal for the first one is about authority and not about the last owner.
        _ = await f.AddMemberAsync("owner2@ds.vn", "Owner Two", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        RequestContext adminCtx = await f.ContextForAsync(admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        (OpStatus equal, _) = await f.Service.CreateAsync(adminCtx, DataSubjectRequestKind.MemberErasure, admin2.Value, Guid.Empty, "admin2@ds.vn").ConfigureAwait(true);
        (OpStatus higher, _) = await f.Service.CreateAsync(adminCtx, DataSubjectRequestKind.MemberErasure, f.Owner.MemberId.Value, Guid.Empty, "owner@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, equal);
        Assert.Equal(OpStatus.Forbidden, higher);
        Assert.Empty(f.Ds.Requests);
    }

    [Fact]
    public async Task Create_Erasure_AlreadyErased_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        f.Ds.MarkMemberErased(f.Owner.OrganizationId, target);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, target.Value, Guid.Empty, "bob@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
    }

    [Fact]
    public async Task Create_Erasure_OrganizationLegalHold_IsConflict_QueuesBlockedRow_AndAudits()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        f.Ds.SetLegalHold(f.Owner.OrganizationId, true);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, target.Value, Guid.Empty, "bob@ds.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        DataSubjectRequest row = Assert.Single(f.Ds.Requests);
        Assert.Equal(DataSubjectRequestStatus.Blocked, row.Status);
        AuditLogEntry audit = Assert.Single(f.Ds.Audits);
        Assert.Equal(AuditAction.DataSubjectRequestBlocked, audit.Action);
        Assert.Equal(AuditTargetKind.DataSubjectRequest, audit.TargetKind);
        Assert.Equal(row.Id, audit.TargetId);
    }

    [Fact]
    public async Task Create_ContactErasure_UnderLegalHold_IsBlocked()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.NewGuid();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);
        f.Ds.SetLegalHold(f.Owner.OrganizationId, true);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactErasure, Guid.Empty, contact, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Equal(DataSubjectRequestStatus.Blocked, Assert.Single(f.Ds.Requests).Status);
    }

    [Fact]
    public async Task Create_ContactErasure_QueuesKind3Row()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.NewGuid();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactErasure, Guid.Empty, contact, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        DataSubjectRequest row = Assert.Single(f.Ds.Requests);
        Assert.Equal(contact, row.SubjectContactId);
        Assert.Null(row.SubjectMemberId);
    }

    [Fact]
    public async Task Create_Export_UnderLegalHold_Succeeds()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        f.Ds.SetLegalHold(f.Owner.OrganizationId, true);

        (OpStatus status, Guid id) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(DataSubjectRequestStatus.Queued, Assert.Single(f.Ds.Requests).Status);
        Assert.Equal(AuditAction.DataSubjectExportRequested, Assert.Single(f.Ds.Audits).Action);
    }

    [Fact]
    public async Task Create_Twice_ReturnsSameRequestId()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus s1, Guid first) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);
        (OpStatus s2, Guid second) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, s1);
        Assert.Equal(OpStatus.Ok, s2);
        Assert.Equal(first, second);
        _ = Assert.Single(f.Ds.Requests);
        _ = Assert.Single(f.Ds.Audits);
    }

    [Fact]
    public async Task Create_ForeignOrganizationMember_IsNotFound()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB) = await new ServerBootstrapService(f.Store, f.Store, f.Store, f.Store, f.Time).BootstrapAsync(
            new BootstrapOrganizationCommand
            {
                OrganizationSlug = "other-organization",
                OrganizationName = "Other",
                OwnerEmail = "owner@other.vn",
                OwnerDisplayName = "Other Owner",
                OwnerPassword = "Owner-Password-123!",
            }).ConfigureAwait(true);
        Assert.NotEqual(f.Owner.OrganizationId, organizationB);

        (OpStatus status, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, ownerB.Value, Guid.Empty, string.Empty).ConfigureAwait(true);
        (OpStatus erase, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.MemberErasure, ownerB.Value, Guid.Empty, "owner@other.vn").ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Equal(OpStatus.NotFound, erase);
        Assert.Empty(f.Ds.Requests);
    }

    [Fact]
    public async Task AuditDetail_ContainsOnlyIntegers()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        AuditLogEntry audit = Assert.Single(f.Ds.Audits);
        using JsonDocument doc = JsonDocument.Parse(audit.DetailJson!);
        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
        {
            Assert.Equal(JsonValueKind.Number, p.Value.ValueKind);
        }

        Assert.DoesNotContain("bob", audit.DetailJson!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_ComputesOverdue_ClampsLimit_AndRequiresAPermission()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        _ = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        (OpStatus fresh, IReadOnlyList<DataSubjectRequestView> items) = await f.Service.ListAsync(f.Owner, 1000, Guid.Empty).ConfigureAwait(true);
        f.Time.Advance(TimeSpan.FromDays(16));
        (_, IReadOnlyList<DataSubjectRequestView> late) = await f.Service.ListAsync(f.Owner, 0, Guid.Empty).ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain@ds.vn", "Plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext plainCtx = await f.ContextForAsync(plain, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        (OpStatus denied, _) = await f.Service.ListAsync(plainCtx, 10, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, fresh);
        Assert.False(Assert.Single(items).IsOverdue);
        Assert.True(Assert.Single(late).IsOverdue);
        Assert.Equal(OpStatus.Forbidden, denied);
    }

    [Fact]
    public async Task Create_ContactExport_QueuesKind6_AndTheLogNamesTheContactByIdOnly()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);

        (OpStatus status, Guid id) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, contact, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        DataSubjectRequest row = Assert.Single(f.Ds.Requests);
        Assert.Equal(id, row.Id);
        Assert.Equal(DataSubjectRequestKind.ContactExport, row.Kind);
        Assert.Equal(contact, row.SubjectContactId);
        Assert.Null(row.SubjectMemberId);
        AuditLogEntry audit = Assert.Single(f.Ds.Audits);
        Assert.Equal(AuditAction.DataSubjectExportRequested, audit.Action);
        Assert.Equal(AuditTargetKind.OmniContact, audit.TargetKind);
        Assert.Equal(contact, audit.TargetId);
        Assert.Null(audit.TargetMemberId);
        using JsonDocument detail = JsonDocument.Parse(audit.DetailJson!);
        Assert.Equal(["kind", "requestId"], [.. detail.RootElement.EnumerateObject().Select(static p => p.Name)]);
    }

    [Fact]
    public async Task Create_ContactExport_NeedsTheExportPermission_NotTheErasureOne()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain@ds.vn", "Plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId auditor = await f.AddMemberAsync("aud@ds.vn", "Auditor", SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        f.Ds.AddContact(f.Owner.OrganizationId, contact);

        (OpStatus refused, _) = await f.Service.CreateAsync(await f.ContextForAsync(plain, SystemRoleCatalog.MemberSlug).ConfigureAwait(true), DataSubjectRequestKind.ContactExport, Guid.Empty, contact, string.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, refused);
        Assert.Empty(f.Ds.Requests);

        (OpStatus allowed, _) = await f.Service.CreateAsync(await f.ContextForAsync(auditor, SystemRoleCatalog.AuditorSlug).ConfigureAwait(true), DataSubjectRequestKind.ContactExport, Guid.Empty, contact, string.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, allowed);
    }

    [Fact]
    public async Task Create_ContactExport_ErasedIsRefused_UnknownIsNotFound_HoldDoesNotBlock()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid erased = Guid.CreateVersion7();
        Guid held = Guid.CreateVersion7();
        f.Ds.AddContact(f.Owner.OrganizationId, erased, erased: true);
        f.Ds.AddContact(f.Owner.OrganizationId, held);
        f.Ds.SetLegalHold(f.Owner.OrganizationId, true);

        Assert.Equal(OpStatus.Conflict, (await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, erased, string.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, Guid.CreateVersion7(), string.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, Guid.Empty, string.Empty).ConfigureAwait(true)).Status);
        Assert.Empty(f.Ds.Requests);

        Assert.Equal(OpStatus.Ok, (await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, held, string.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(DataSubjectRequestStatus.Queued, Assert.Single(f.Ds.Requests).Status);
    }

    [Fact]
    public async Task Create_ContactExport_OfAMergedId_IsOfTheContactItWasMergedInto_AndTwoAtOnceAreOne()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid root = Guid.CreateVersion7();
        Guid merged = Guid.CreateVersion7();
        f.Ds.AddContact(f.Owner.OrganizationId, root);
        f.Ds.AddContact(f.Owner.OrganizationId, merged);
        f.Ds.MergeContact(f.Owner.OrganizationId, merged, root);

        (OpStatus Status, Guid RequestId)[] results = await Task.WhenAll(
            f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, merged, string.Empty),
            f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.ContactExport, Guid.Empty, root, string.Empty)).ConfigureAwait(true);

        Assert.All(results, static r => Assert.Equal(OpStatus.Ok, r.Status));
        Assert.Equal(results[0].RequestId, results[1].RequestId);
        Assert.Equal(root, Assert.Single(f.Ds.Requests).SubjectContactId);
    }

    [Fact]
    public async Task Download_OfAContactExport_GivesTheRequesterItsAddress()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7), DataSubjectRequestKind.ContactExport).ConfigureAwait(true);

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.StartsWith("https://objects.test/", url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_BeforeReady_IsNotFound()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        (_, Guid id) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.Export, target.Value, Guid.Empty, string.Empty).ConfigureAwait(true);

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(url);
    }

    [Fact]
    public async Task Download_AfterExpiry_IsNotFound()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7)).ConfigureAwait(true);
        f.Time.Advance(TimeSpan.FromDays(8));

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(url);
    }

    [Fact]
    public async Task Download_WritesAuditBeforeReturningUrl()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7)).ConfigureAwait(true);

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.StartsWith("https://objects.test/", url, StringComparison.Ordinal);
        IReadOnlyList<AuditLogListItem> audits = await f.Store.ListAuditEntriesAsync(f.Owner.OrganizationId, new AuditLogQuery { Actions = [AuditAction.DataSubjectExportDownloaded], Limit = 10 }).ConfigureAwait(true);
        _ = Assert.Single(audits);
    }

    [Fact]
    public async Task Download_AuditFailure_IsUnavailable_AndReturnsNoUrl()
    {
        Fixture f = await Fixture.CreateAsync(failingAudit: true).ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7)).ConfigureAwait(true);

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, status);
        Assert.Empty(url);
    }

    [Fact]
    public async Task Download_WithoutExportPermission_IsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7)).ConfigureAwait(true);
        MemberId plain = await f.AddMemberAsync("plain@ds.vn", "Plain", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        RequestContext plainCtx = await f.ContextForAsync(plain, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        (OpStatus status, _) = await f.Service.IssueExportDownloadAsync(plainCtx, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task Download_ByAnotherAdministrator_IsNotFound_AndRequesterStillSucceeds()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Guid id = await f.AddCompletedExportAsync(s_now.AddDays(7)).ConfigureAwait(true);
        MemberId otherAdmin = await f.AddMemberAsync("admin2@ds.vn", "Admin Two", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        RequestContext otherCtx = await f.ContextForAsync(otherAdmin, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        (OpStatus other, string otherUrl) = await f.Service.IssueExportDownloadAsync(otherCtx, id).ConfigureAwait(true);
        (OpStatus requester, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, id).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, other);
        Assert.Empty(otherUrl);
        Assert.Equal(OpStatus.Ok, requester);
        Assert.NotEmpty(url);
        IReadOnlyList<AuditLogListItem> audits = await f.Store.ListAuditEntriesAsync(f.Owner.OrganizationId, new AuditLogQuery { Actions = [AuditAction.DataSubjectExportDownloaded], Limit = 10 }).ConfigureAwait(true);
        _ = Assert.Single(audits);
    }

    [Fact]
    public async Task MemberAdmin_Enable_ErasedMember_IsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug, MemberStatus.Disabled).ConfigureAwait(true);
        f.Ds.MarkMemberErased(f.Owner.OrganizationId, target);

        OpStatus status = await f.Admin.SetDisabledAsync(f.Owner, target, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Equal(MemberStatus.Disabled, (await f.Store.GetMemberAsync(f.Owner.OrganizationId, target).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task MemberAdmin_ResetPasswordAndUpdate_ErasedMember_AreConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        MemberId target = await f.AddMemberAsync("bob@ds.vn", "Bob", SystemRoleCatalog.MemberSlug, MemberStatus.Disabled).ConfigureAwait(true);
        f.Ds.MarkMemberErased(f.Owner.OrganizationId, target);

        Assert.Equal(OpStatus.Conflict, await f.Admin.ResetPasswordAsync(f.Owner, target, "New-Password-123!").ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await f.Admin.UpdateAsync(f.Owner, target, "Bob", "bob2@ds.vn").ConfigureAwait(true));
    }

    [Fact]
    public async Task SignIn_ErasedMember_FailsLikeDisabled()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        // Erasure leaves a disabled member without e-mail and password hash.
        _ = await f.AddMemberAsync(null, string.Empty, SystemRoleCatalog.MemberSlug, MemberStatus.Disabled).ConfigureAwait(true);
        MemberPermissionResolver resolver = new(f.Store, f.Store, f.Store, f.Realtime, f.Time);
        IdentitySessionService sessions = new(
            f.Store,
            f.Store,
            f.Store,
            new ConnectionAuthThrottle(),
            resolver,
            f.Realtime,
            f.Time,
            NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), f.Store);

        SignInWithPasswordOutcome outcome = await sessions.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1UL,
            OrganizationSlug = "ds-organization",
            Email = "bob@ds.vn",
            Password = "Temp-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.Failure is IdentityAuthFailure.InvalidCredentials or IdentityAuthFailure.AccountDisabled);
    }

    private sealed class FailingAuditWriter : IAuditLogWriter
    {
        public Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
            => throw new InvalidOperationException("audit store down");
    }

    private sealed class RecordingRealtimeControl : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class Fixture
    {
        private Fixture(
            InMemoryIdentityStore store,
            InMemoryDataSubjectStore ds,
            InMemoryStorageObjectStore objects,
            DataSubjectService service,
            MemberAdminService admin,
            FakeTimeProvider time,
            RecordingRealtimeControl realtime)
        {
            this.Store = store;
            this.Ds = ds;
            this.Objects = objects;
            this.Service = service;
            this.Admin = admin;
            this.Time = time;
            this.Realtime = realtime;
        }

        public InMemoryIdentityStore Store { get; }

        public InMemoryDataSubjectStore Ds { get; }

        public InMemoryStorageObjectStore Objects { get; }

        public DataSubjectService Service { get; }

        public MemberAdminService Admin { get; }

        public FakeTimeProvider Time { get; }

        public RecordingRealtimeControl Realtime { get; }

        public RequestContext Owner { get; private set; }

        public static async Task<Fixture> CreateAsync(bool failingAudit = false)
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            InMemoryIdentityStore store = new();
            InMemoryDataSubjectStore ds = new(store);
            InMemoryStorageObjectStore objects = new();
            RecordingRealtimeControl realtime = new();
            (OrganizationId organizationId, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = "ds-organization",
                    OrganizationName = "Ds Organization",
                    OwnerEmail = "owner@ds.vn",
                    OwnerDisplayName = "Owner",
                    OwnerPassword = "Owner-Password-123!",
                }).ConfigureAwait(false);

            MemberPermissionResolver resolver = new(store, store, store, realtime, time);
            IAuditLogWriter audit = failingAudit ? new FailingAuditWriter() : store;
            DataSubjectService service = new(ds, ds, store, resolver, objects, new InMemoryStoredObjectWriter(), audit, time, new DataSubjectSettings());
            MemberAdminService admin = new(store, store, store, resolver, realtime, time, new InMemoryPushDeviceRegistry(), ds, store);
            Fixture fixture = new(store, ds, objects, service, admin, time, realtime);
            fixture.Owner = await fixture.ContextForAsync(organizationId, ownerId, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
            return fixture;
        }

        public Task<RequestContext> ContextForAsync(MemberId memberId, string roleSlug)
            => this.ContextForAsync(this.Owner.OrganizationId, memberId, roleSlug);

        public async Task<RequestContext> ContextForAsync(OrganizationId organizationId, MemberId memberId, string roleSlug)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            OrganizationRoleDefinition role = roles.Single(r => r.Slug == roleSlug);
            return new RequestContext(
                organizationId,
                memberId,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([role]),
                1,
                1UL,
                CancellationToken.None);
        }

        public async Task<MemberId> AddMemberAsync(string? email, string name, string roleSlug, MemberStatus status = MemberStatus.Active)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
            RoleId roleId = roles.Single(r => r.Slug == roleSlug).Id;
            MemberId id = MemberId.NewVersion7();
            await this.Store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = id,
                    DisplayName = name,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = status,
                    PasswordHash = email is null ? null : Pbkdf2.Encoded.Hash("Temp-Password-123!"),
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(roleId, null)],
                AuditLogEntry.Create(organizationId, this.Owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: id))
                .ConfigureAwait(false);
            return id;
        }

        public async Task<Guid> AddCompletedExportAsync(DateTimeOffset expiresAt, DataSubjectRequestKind kind = DataSubjectRequestKind.Export)
        {
            OrganizationId organizationId = this.Owner.OrganizationId;
            MemberId subject = await this.AddMemberAsync("export-subject@ds.vn", "Subject", SystemRoleCatalog.MemberSlug).ConfigureAwait(false);
            StorageObjectId objectId = StorageObjectId.NewVersion7();
            await this.Objects.CreatePendingObjectAsync(
                organizationId,
                new StorageObjectRecord
                {
                    OrganizationId = organizationId,
                    Id = objectId,
                    UploaderId = this.Owner.MemberId,
                    Purpose = StorageObjectPurpose.DataExport,
                    ObjectKey = StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.DataExport, objectId),
                    OriginalFileName = "member-export.zip",
                    ContentType = "application/zip",
                    SizeBytes = 100,
                    Status = StorageObjectStatus.Committed,
                    CreatedAt = s_now,
                }).ConfigureAwait(false);
            Guid requestId = Guid.CreateVersion7();
            _ = await this.Ds.InsertAsync(
                new DataSubjectRequest
                {
                    OrganizationId = organizationId,
                    Id = requestId,
                    Kind = kind,
                    SubjectMemberId = kind == DataSubjectRequestKind.Export ? subject : null,
                    SubjectContactId = kind == DataSubjectRequestKind.ContactExport ? Guid.CreateVersion7() : null,
                    Status = DataSubjectRequestStatus.Completed,
                    RequestedBy = this.Owner.MemberId,
                    RequestedAt = s_now,
                    DueAt = s_now.AddDays(15),
                    NextAttemptAt = s_now,
                    CompletedAt = s_now,
                    ExpiresAt = expiresAt,
                    ResultObjectId = objectId,
                    ResultSizeBytes = 100,
                },
                audit: null).ConfigureAwait(false);
            return requestId;
        }
    }
}
