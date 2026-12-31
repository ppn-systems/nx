// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>Pins what password sign-in reveals (and when) for suspended, disabled and invited accounts.</summary>
public sealed class SignInAccountStateTests
{
    private const string Password = "Test-Password-123!";

    [Fact]
    public async Task SignIn_SuspendedOrganization_CorrectPassword_ReturnsOrganizationSuspended_NoSession()
    {
        SessionResumeCharacterizationTests.ResumeHarness h = new();
        SessionResumeCharacterizationTests.Scenario s = await h.SeedAsync(createSession: false).ConfigureAwait(true);
        OrganizationRecord organization = (await h.Store.GetOrganizationAsync(s.OrganizationId).ConfigureAwait(true))!;
        await h.Store.UpsertOrganizationAsync(organization with { Status = OrganizationStatus.Suspended }).ConfigureAwait(true);
        List<AuditLogEntry> audit = [];
        IdentitySessionService service = CreateService(h, audit);

        SignInWithPasswordOutcome outcome = await service.SignInWithPasswordAsync(Command(Password)).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.OrganizationSuspended, outcome.Failure);
        Assert.Equal(string.Empty, outcome.SessionToken);
        Assert.Equal(AuditAction.PasswordSignInFailed, Assert.Single(audit).Action);
    }

    [Fact]
    public async Task SignIn_DisabledMember_CorrectPassword_ReturnsAccountDisabled_NoSession()
    {
        SessionResumeCharacterizationTests.ResumeHarness h = new();
        SessionResumeCharacterizationTests.Scenario s = await h.SeedAsync(status: MemberStatus.Disabled, createSession: false).ConfigureAwait(true);
        List<AuditLogEntry> audit = [];
        IdentitySessionService service = CreateService(h, audit);

        SignInWithPasswordOutcome outcome = await service.SignInWithPasswordAsync(Command(Password)).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.AccountDisabled, outcome.Failure);
        Assert.Equal(string.Empty, outcome.SessionToken);
        Assert.Equal(AuditAction.PasswordSignInFailed, Assert.Single(audit).Action);
        MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
        Assert.Equal(MemberStatus.Disabled, member.Status);
    }

    [Fact]
    public async Task SignIn_InvitedMember_CorrectPassword_Succeeds_AndActivatesMember()
    {
        SessionResumeCharacterizationTests.ResumeHarness h = new();
        SessionResumeCharacterizationTests.Scenario s = await h.SeedAsync(status: MemberStatus.Invited, createSession: false).ConfigureAwait(true);
        IdentitySessionService service = CreateService(h, []);

        SignInWithPasswordOutcome outcome = await service.SignInWithPasswordAsync(Command(Password)).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.None, outcome.Failure);
        MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
        Assert.Equal(MemberStatus.Active, member.Status);
    }

    [Fact]
    public async Task SignIn_DisabledMember_WrongPassword_ReturnsInvalidCredentials()
    {
        SessionResumeCharacterizationTests.ResumeHarness h = new();
        _ = await h.SeedAsync(status: MemberStatus.Disabled, createSession: false).ConfigureAwait(true);
        IdentitySessionService service = CreateService(h, []);

        SignInWithPasswordOutcome outcome = await service.SignInWithPasswordAsync(Command("Wrong-Password-999!")).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
    }

    private static SignInWithPasswordCommand Command(string password)
        => new()
        {
            ConnectionKey = 1,
            OrganizationSlug = "school-a",
            Email = "user@school.vn",
            Password = password,
            DeviceId = Guid.NewGuid(),
            DeviceName = "TestDevice",
        };

    private static IdentitySessionService CreateService(SessionResumeCharacterizationTests.ResumeHarness h, List<AuditLogEntry> audit)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        return new IdentitySessionService(
            h.Store,
            h.Store,
            h.Store,
            new ConnectionAuthThrottle(),
            h.Resolver,
            h.Realtime,
            time,
            NullLogger<IdentitySessionService>.Instance,
            h.Push,
            new ListAuditWriter(audit));
    }

    private sealed class ListAuditWriter(List<AuditLogEntry> entries) : IIdentityAuditWriter
    {
        public Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
        {
            entries.Add(entry);
            return Task.CompletedTask;
        }
    }
}
