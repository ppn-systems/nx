// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Identity.Sessions;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Sessions;
using Nx.Server.TestDoubles.Identity;
using Xunit;
using ResumeHarness = Nx.Application.Tests.Identity.Sessions.SessionResumeCharacterizationTests.ResumeHarness;
using Scenario = Nx.Application.Tests.Identity.Sessions.SessionResumeCharacterizationTests.Scenario;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>A resume whose reply never reached the client: the retired token is answered with its replacement inside the overlap window.</summary>
public sealed class SessionResumeLostReplyTests
{
    private static readonly TimeSpan s_insideWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_pastWindow = DeviceSessionRecord.RotationOverlapWindow + TimeSpan.FromSeconds(5);

    [Fact]
    public async Task LostReply_TokenReceivedInsideTheWindow_StillResumesAfterIt()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        h.Time.Advance(s_insideWindow);
        AuthenticateSessionOutcome overlap = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(s_pastWindow);
        string held = overlap.RotatedSessionToken.Length > 0 ? overlap.RotatedSessionToken : s.Token;
        AuthenticateSessionOutcome later = await h.Service.AuthenticateSessionAsync(held, s.DeviceId).ConfigureAwait(true);

        Assert.True(later.Succeeded);
        Assert.NotEmpty(later.RotatedSessionToken);
        Assert.NotEqual(held, later.RotatedSessionToken);
    }

    [Fact]
    public async Task TwoOverlapResumes_GiveTheReplacementToken_AndDoNotRotate()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        AuthenticateSessionOutcome rotated = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        DeviceSessionRecord before = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;

        h.Time.Advance(TimeSpan.FromSeconds(10));
        AuthenticateSessionOutcome first = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(10));
        AuthenticateSessionOutcome second = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.Equal(rotated.RotatedSessionToken, first.RotatedSessionToken);
        Assert.Equal(rotated.RotatedSessionToken, second.RotatedSessionToken);
        DeviceSessionRecord after = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;
        Assert.True(BitwiseOperations.FixedTimeEquals(before.TokenHash, after.TokenHash));
        Assert.Equal(before.PrevValidUntil, after.PrevValidUntil);
    }

    [Fact]
    public async Task AfterAFurtherRotation_TheFirstTokenGetsNoToken()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        AuthenticateSessionOutcome first = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        AuthenticateSessionOutcome second = await h.Service.AuthenticateSessionAsync(first.RotatedSessionToken, s.DeviceId).ConfigureAwait(true);
        Assert.NotEmpty(second.RotatedSessionToken);

        AuthenticateSessionOutcome stale = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(stale.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, stale.Failure);
        Assert.Empty(stale.RotatedSessionToken);
    }

    [Fact]
    public async Task AnotherProcessKey_AnswersTheOverlapWithAnEmptyToken()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        IdentitySessionService restarted = Restarted(h);

        AuthenticateSessionOutcome overlap = await restarted.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(overlap.Succeeded);
        Assert.Empty(overlap.RotatedSessionToken);
    }

    [Fact]
    public async Task EachReissue_WritesOneAuditRowWithIdsOnly()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        Assert.Empty(await ReissuesAsync(h, s).ConfigureAwait(true));

        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        AuditLogEntry entry = Assert.Single(await ReissuesAsync(h, s).ConfigureAwait(true));
        Assert.Equal(s.OrganizationId, entry.OrganizationId);
        Assert.Equal(s.MemberId, entry.ActorMemberId);
        Assert.Equal(s.MemberId, entry.TargetMemberId);
        Assert.Equal(s.SessionId, entry.TargetSessionId);
        Assert.Null(entry.DetailJson);

        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        Assert.Equal(2, (await ReissuesAsync(h, s).ConfigureAwait(true)).Length);
    }

    [Fact]
    public async Task AnOverlapWithoutAToken_AndTheTheftPath_WriteNoReissueRow()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        IdentitySessionService restarted = Restarted(h);

        AuthenticateSessionOutcome empty = await restarted.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(s_pastWindow);
        AuthenticateSessionOutcome theft = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(empty.Succeeded);
        Assert.False(theft.Succeeded);
        Assert.Empty(await ReissuesAsync(h, s).ConfigureAwait(true));
    }

    [Fact]
    public async Task WhenTheAuditRowCannotBeWritten_NoTokenIsGivenOut()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        DeviceSessionRecord before = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;
        h.Store.FailReissueAudit = true;
        h.Time.Advance(s_insideWindow);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId)).ConfigureAwait(true);

        Assert.Equal(before, await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true));
        Assert.Empty(await ReissuesAsync(h, s).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("member", IdentityAuthFailure.AccountDisabled)]
    [InlineData("organization", IdentityAuthFailure.OrganizationSuspended)]
    [InlineData("session", IdentityAuthFailure.SessionExpired)]
    [InlineData("device", IdentityAuthFailure.SessionRevoked)]
    public async Task InsideTheWindow_ARefusedResumeGetsNoToken(string refusal, IdentityAuthFailure expected)
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        Guid deviceId = s.DeviceId;
        AuditLogEntry audit = AuditLogEntry.Create(s.OrganizationId, s.MemberId, AuditAction.MemberDisabled, h.Time.GetUtcNow(), targetMemberId: s.MemberId);

        switch (refusal)
        {
            case "member":
                // Written over the row so that the session stays live and the member check is what refuses.
                MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
                await h.Store.CreateProvisionedMemberAsync(s.OrganizationId, member with { Status = MemberStatus.Disabled }, [], audit).ConfigureAwait(true);
                break;
            case "organization":
                OrganizationRecord organization = (await h.Store.GetOrganizationAsync(s.OrganizationId).ConfigureAwait(true))!;
                await h.Store.UpsertOrganizationAsync(organization with { Status = OrganizationStatus.Suspended }).ConfigureAwait(true);
                break;
            case "session":
                Assert.True(await h.Store.RevokeDeviceSessionAsync(s.OrganizationId, s.SessionId, null, SessionRevokeReason.AdminRevoked, h.Time.GetUtcNow(), audit).ConfigureAwait(true));
                break;
            default:
                deviceId = Guid.NewGuid();
                break;
        }

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, deviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(expected, outcome.Failure);
        Assert.Empty(outcome.RotatedSessionToken);
    }

    // The same stores under a new service, so under a new process key.
    private static IdentitySessionService Restarted(ResumeHarness h)
        => new(
            h.Organizations,
            h.Members,
            h.Sessions,
            h.Throttle,
            h.Resolver,
            h.Realtime,
            h.Time,
            NullLogger<IdentitySessionService>.Instance,
            h.Push,
            new InMemoryIdentityStore());

    private static async Task<AuditLogEntry[]> ReissuesAsync(ResumeHarness h, Scenario s)
        => [.. (await h.Store.ListAuditEntriesAsync(
            s.OrganizationId,
            new AuditLogQuery { Actions = [AuditAction.SessionTokenReissued], Limit = 100 }).ConfigureAwait(false)).Select(static a => a.Entry)];
}
