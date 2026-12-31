// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class PrivacyNoticeServiceTests
{
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetStatus_NeverAcknowledged_ReturnsNullLatest()
    {
        Fixture f = new();

        (OpStatus status, PrivacyAckRecord? latest) = await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member));

        Assert.Equal(OpStatus.Ok, status);
        Assert.Null(latest);
    }

    [Fact]
    public async Task Acknowledge_CurrentVersion_RecordsRowWithClockTimestamp()
    {
        Fixture f = new();

        OpStatus status = await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion);

        Assert.Equal(OpStatus.Ok, status);
        PrivacyAckRecord? latest = (await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member))).Latest;
        Assert.NotNull(latest);
        Assert.Equal(PrivacyNoticePolicy.CurrentVersion, latest.Version);
        Assert.Equal(s_t0, latest.AcknowledgedAt);
    }

    [Fact]
    public async Task Acknowledge_SecondTime_KeepsFirstTimestampAndReturnsOk()
    {
        Fixture f = new();
        _ = await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion);
        f.Time.Advance(TimeSpan.FromHours(3));

        OpStatus second = await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion);

        Assert.Equal(OpStatus.Ok, second);
        Assert.Equal(s_t0, (await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member))).Latest!.AcknowledgedAt);
    }

    [Fact]
    public async Task Acknowledge_OldVersion_ReturnsInvalid()
    {
        Fixture f = new();

        Assert.Equal(OpStatus.Invalid, await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), 0));
        Assert.Null((await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member))).Latest);
    }

    [Fact]
    public async Task Acknowledge_FutureVersion_ReturnsInvalid()
    {
        Fixture f = new();

        Assert.Equal(OpStatus.Invalid, await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion + 1));
        Assert.Null((await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member))).Latest);
    }

    [Fact]
    public async Task GetStatus_OrganizationBMember_NeverSeesOrganizationAAcknowledgement()
    {
        Fixture f = new();
        _ = await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion);

        // Same member-id value in a different organization.
        (OpStatus status, PrivacyAckRecord? latest) = await f.Service.GetStatusAsync(f.Context(f.OrganizationB, f.Member));

        Assert.Equal(OpStatus.Ok, status);
        Assert.Null(latest);
    }

    [Fact]
    public async Task CurrentVersionBump_MakesPreviousAcknowledgementStale()
    {
        Fixture f = new();
        _ = await f.Service.AcknowledgeAsync(f.Context(f.OrganizationA, f.Member), PrivacyNoticePolicy.CurrentVersion);
        PrivacyAckRecord latest = (await f.Service.GetStatusAsync(f.Context(f.OrganizationA, f.Member))).Latest!;

        // The client treats a member as needing the notice when AcknowledgedVersion < CurrentVersion
        // (PrivacyNoticeStatusSnapshot.NeedsAcknowledgement); the server reports exactly those two numbers.
        int bumpedCurrent = PrivacyNoticePolicy.CurrentVersion + 1;

        Assert.Equal(1, latest.Version);
        Assert.True(latest.Version < bumpedCurrent);
        Assert.False(latest.Version < PrivacyNoticePolicy.CurrentVersion);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Time = new FakeTimeProvider(s_t0);
            this.Service = new PrivacyNoticeService(this.Store, this.Time);
        }

        public InMemoryIdentityStore Store { get; } = new();

        public FakeTimeProvider Time { get; }

        public PrivacyNoticeService Service { get; }

        public OrganizationId OrganizationA { get; } = OrganizationId.NewVersion7();

        public OrganizationId OrganizationB { get; } = OrganizationId.NewVersion7();

        public MemberId Member { get; } = MemberId.NewVersion7();

        public RequestContext Context(OrganizationId organization, MemberId member)
            => new(
                organization,
                member,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([]),
                1,
                1UL,
                CancellationToken.None);
    }
}
