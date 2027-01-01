// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class AuthenticationJournalTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly OrganizationId _organization = RealtimeIds.NewOrganization();
    private readonly MemberId _member = RealtimeIds.NewMember();
    private readonly DeviceSessionId _session = DeviceSessionId.NewVersion7();

    private AuthenticationCheck Check(AuthenticationJournal journal, PendingAuthentication pending)
        => journal.Check(pending, _organization, _member, _session);

    private void Revoke(AuthenticationJournal journal, OrganizationId organization, MemberId member, DeviceSessionId session)
        => journal.RecordRevocation(organization, member, session, SessionRevokeReason.AdminRevoked);

    [Fact]
    public async Task RevocationThroughRealtimeControl_OfAnotherOrganizationMemberOrDevice_LeavesTheBindAlone()
    {
        RealtimeTestKit kit = new();
        SessionRealtimeControl control = new(kit.Registry, new ConnectionGroupMembership(kit.Hub, kit.Groups, kit.Registry));
        PendingAuthentication pending = kit.Registry.BeginAuthentication();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();

        await control.DisconnectDeviceSessionAsync(otherOrganization, _member, _session, SessionRevokeReason.AdminRevoked, CancellationToken.None);
        await control.DisconnectMemberAsync(otherOrganization, _member, SessionRevokeReason.AdminRevoked, CancellationToken.None);
        await control.DisconnectDeviceSessionAsync(_organization, _member, DeviceSessionId.NewVersion7(), SessionRevokeReason.AdminRevoked, CancellationToken.None);
        await control.DisconnectMemberAsync(_organization, RealtimeIds.NewMember(), SessionRevokeReason.AdminRevoked, CancellationToken.None);

        Assert.Equal(AuthenticationVerdict.Live, kit.Registry.CheckAuthentication(pending, _organization, _member, _session).Verdict);
    }

    [Fact]
    public async Task DisconnectingTheWholeMember_RevokesAnAuthenticationAlreadyRunning_AndNotOneBegunAfter()
    {
        RealtimeTestKit kit = new();
        SessionRealtimeControl control = new(kit.Registry, new ConnectionGroupMembership(kit.Hub, kit.Groups, kit.Registry));
        PendingAuthentication running = kit.Registry.BeginAuthentication();

        await control.DisconnectMemberAsync(_organization, _member, SessionRevokeReason.UserSignOut, CancellationToken.None);
        PendingAuthentication after = kit.Registry.BeginAuthentication();

        AuthenticationCheck refused = kit.Registry.CheckAuthentication(running, _organization, _member, _session);
        Assert.Equal(AuthenticationVerdict.Revoked, refused.Verdict);
        Assert.Equal(SessionRevokeReason.UserSignOut, refused.Reason);
        Assert.Equal(AuthenticationVerdict.Live, kit.Registry.CheckAuthentication(after, _organization, _member, _session).Verdict);
    }

    [Fact]
    public void RevocationOfTheSessionOrTheWholeMember_IsRevoked()
    {
        AuthenticationJournal journal = new(_time);
        PendingAuthentication device = journal.Begin();
        this.Revoke(journal, _organization, _member, _session);
        PendingAuthentication member = journal.Begin();
        this.Revoke(journal, _organization, _member, DeviceSessionId.Empty);

        Assert.Equal(_session, this.Check(journal, device).RevokedSessionId);
        Assert.Equal(AuthenticationVerdict.Revoked, this.Check(journal, member).Verdict);
        Assert.Equal(DeviceSessionId.Empty, this.Check(journal, member).RevokedSessionId);
    }

    [Fact]
    public void NothingIsKept_WhenNoAuthenticationRuns_OrAfterTheLastOneEnds()
    {
        AuthenticationJournal journal = new(_time);
        this.Revoke(journal, _organization, _member, _session);
        Assert.Equal(0, journal.Count);

        PendingAuthentication first = journal.Begin();
        this.Revoke(journal, _organization, _member, _session);
        PendingAuthentication second = journal.Begin();
        this.Revoke(journal, RealtimeIds.NewOrganization(), _member, _session);
        Assert.Equal(2, journal.Count);

        journal.End(first);
        Assert.Equal(1, journal.Count);
        Assert.Equal(AuthenticationVerdict.Live, this.Check(journal, second).Verdict);

        journal.End(second);
        Assert.Equal(0, journal.Count);
    }

    [Fact]
    public void OverTheLimitOfOneOrganization_TheOldestGoes_AndOnlyThatOrganizationIsUnknown()
    {
        AuthenticationJournal journal = new(_time, maxEntries: 2);
        PendingAuthentication pending = journal.Begin();
        OrganizationId other = RealtimeIds.NewOrganization();
        this.Revoke(journal, other, _member, _session);
        for (int i = 0; i < 3; i++)
        {
            this.Revoke(journal, _organization, RealtimeIds.NewMember(), DeviceSessionId.NewVersion7());
        }

        Assert.Equal(3, journal.Count);
        Assert.Equal(AuthenticationVerdict.Unknown, this.Check(journal, pending).Verdict);
        Assert.Equal(AuthenticationVerdict.Revoked, journal.Check(pending, other, _member, _session).Verdict);
        Assert.Equal(AuthenticationVerdict.Live, this.Check(journal, journal.Begin()).Verdict);
    }

    [Fact]
    public void AnAuthenticationOlderThanTheMaximumAge_IsUnknown_AndItsEntriesAreDropped()
    {
        AuthenticationJournal journal = new(_time);
        PendingAuthentication stuck = journal.Begin();
        this.Revoke(journal, _organization, _member, DeviceSessionId.NewVersion7());

        _time.Advance(AuthenticationJournal.MaxAge + TimeSpan.FromSeconds(1));
        this.Revoke(journal, _organization, _member, _session);

        Assert.Equal(0, journal.Count);
        Assert.Equal(AuthenticationVerdict.Unknown, this.Check(journal, stuck).Verdict);
    }

    [Fact]
    public void PermissionChangesSinceTheBegin_GiveTheOneWithTheHighestEpoch()
    {
        AuthenticationJournal journal = new(_time);
        PendingAuthentication pending = journal.Begin();
        EffectivePermissionSet newer = RealtimeTestKit.Permissions(_organization, "organization.member.read");

        journal.RecordPermissions(_organization, _member, newer, 3);
        journal.RecordPermissions(_organization, _member, RealtimeTestKit.Permissions(_organization), 2);

        Assert.Same(newer, this.Check(journal, pending).Permissions);
    }
}
