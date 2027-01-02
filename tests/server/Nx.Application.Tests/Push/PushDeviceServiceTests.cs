// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Push;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Push;

public sealed class PushDeviceServiceTests
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();

    private readonly InMemoryPushDeviceRegistry _registry = new();
    private readonly PushDeviceService _service;

    public PushDeviceServiceTests() => _service = new PushDeviceService(_registry);

    [Theory]
    [InlineData(PushProvider.Fcm, PushPlatform.Android, "tok", true)]
    [InlineData(PushProvider.Fcm, PushPlatform.Ios, "tok", true)]
    [InlineData(PushProvider.Apns, PushPlatform.Ios, "tok", true)]
    [InlineData(PushProvider.Apns, PushPlatform.MacOs, "tok", true)]
    [InlineData(PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc", true)]
    [InlineData(PushProvider.Fcm, PushPlatform.Windows, "tok", false)]
    [InlineData(PushProvider.Fcm, PushPlatform.MacOs, "tok", false)]
    [InlineData(PushProvider.Apns, PushPlatform.Android, "tok", false)]
    [InlineData(PushProvider.Apns, PushPlatform.Windows, "tok", false)]
    [InlineData(PushProvider.Wns, PushPlatform.Android, "https://db5.notify.windows.com/x", false)]
    [InlineData(PushProvider.Wns, PushPlatform.Windows, "https://evil.example.com/x", false)]
    [InlineData(PushProvider.Wns, PushPlatform.Windows, "https://notify.windows.com.evil.example.com/x", false)]
    [InlineData(PushProvider.Wns, PushPlatform.Windows, "http://db5.notify.windows.com/x", false)]
    [InlineData(PushProvider.Fcm, PushPlatform.Android, "", false)]
    [InlineData(PushProvider.Fcm, PushPlatform.Android, "has space", false)]
    [InlineData(PushProvider.Fcm, PushPlatform.Android, "tab\there", false)]
    [InlineData((PushProvider)0, PushPlatform.Android, "tok", false)]
    [InlineData(PushProvider.Fcm, (PushPlatform)9, "tok", false)]
    public async Task Register_ValidationMatrix(PushProvider provider, PushPlatform platform, string token, bool accepted)
    {
        RegisterPushDeviceOutcome outcome = await _service.RegisterAsync(Context(MemberId.NewVersion7()), Command(provider, platform, token));

        Assert.Equal(accepted ? OpStatus.Ok : OpStatus.Invalid, outcome.Status);
        Assert.Equal(accepted, outcome.DeviceId != Guid.Empty);
        Assert.Equal(accepted ? 1 : 0, _registry.Rows.Count);
    }

    [Fact]
    public async Task Register_RejectsOverlongTokenAndAppId_AndNormalizesLocale()
    {
        MemberId member = MemberId.NewVersion7();
        RequestContext ctx = Context(member);

        Assert.Equal(OpStatus.Invalid, (await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, new string('a', 4097)))).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, "tok") with { AppId = new string('a', 201) })).Status);
        Assert.Equal(OpStatus.Ok, (await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, new string('a', 4096)))).Status);

        _ = await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, "en") with { Locale = "en-US" });
        _ = await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, "xx") with { Locale = "fr-FR" });

        Assert.Equal("en-US", _registry.Rows[1].Locale);
        Assert.Equal("vi-VN", _registry.Rows[2].Locale);
    }

    [Fact]
    public async Task Register_BindsMemberAndDeviceSession()
    {
        MemberId member = MemberId.NewVersion7();
        RequestContext ctx = Context(member);

        RegisterPushDeviceOutcome outcome = await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, "tok"));

        PushDeviceRecord row = Assert.Single(_registry.Rows);
        Assert.Equal(outcome.DeviceId, row.Id);
        Assert.Equal(member, row.MemberId);
        Assert.Equal(s_organization, row.OrganizationId);
        Assert.Equal(ctx.DeviceSessionId.Value, row.DeviceSessionId);
        Assert.True(_registry.IsActive(row.Id));
    }

    [Fact]
    public async Task Register_SameTokenMovesToNewMemberOfSameOrganization()
    {
        MemberId first = MemberId.NewVersion7();
        MemberId second = MemberId.NewVersion7();

        RegisterPushDeviceOutcome a = await _service.RegisterAsync(Context(first), Command(PushProvider.Fcm, PushPlatform.Android, "shared-phone"));
        RegisterPushDeviceOutcome b = await _service.RegisterAsync(Context(second), Command(PushProvider.Fcm, PushPlatform.Android, "shared-phone"));

        Assert.Equal(a.DeviceId, b.DeviceId);
        Assert.Empty(_registry.Active(s_organization, first));
        _ = Assert.Single(_registry.Active(s_organization, second));
        _ = Assert.Single(_registry.Rows);
    }

    [Fact]
    public async Task Register_TwentyFirstDeviceInvalidatesTheOldest()
    {
        MemberId member = MemberId.NewVersion7();
        RequestContext ctx = Context(member);
        Guid oldest = Guid.Empty;
        for (int i = 0; i < PushDeviceService.MaxActiveDevicesPerMember; i++)
        {
            RegisterPushDeviceOutcome o = await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, $"tok-{i}"));
            oldest = i == 0 ? o.DeviceId : oldest;
        }

        Assert.Equal(20, _registry.Active(s_organization, member).Count);

        RegisterPushDeviceOutcome newest = await _service.RegisterAsync(ctx, Command(PushProvider.Fcm, PushPlatform.Android, "tok-20"));

        Assert.Equal(20, _registry.Active(s_organization, member).Count);
        Assert.DoesNotContain(_registry.Active(s_organization, member), r => r.Id == oldest);
        Assert.Contains(_registry.Active(s_organization, member), r => r.Id == newest.DeviceId);
        Assert.False(_registry.IsActive(Assert.Single(_registry.Rows, r => r.Id == oldest).Id));
    }

    [Fact]
    public async Task Unregister_OwnDeviceInvalidates_ForeignOrUnknownIsNoOpSuccess()
    {
        MemberId owner = MemberId.NewVersion7();
        MemberId stranger = MemberId.NewVersion7();
        RegisterPushDeviceOutcome reg = await _service.RegisterAsync(Context(owner), Command(PushProvider.Fcm, PushPlatform.Android, "tok"));

        Assert.Equal(OpStatus.Ok, await _service.UnregisterAsync(Context(stranger), reg.DeviceId));
        Assert.Equal(OpStatus.Ok, await _service.UnregisterAsync(Context(owner), Guid.NewGuid()));
        Assert.Equal(OpStatus.Ok, await _service.UnregisterAsync(Context(owner), Guid.Empty));
        _ = Assert.Single(_registry.Active(s_organization, owner));

        Assert.Equal(OpStatus.Ok, await _service.UnregisterAsync(Context(owner), reg.DeviceId));
        Assert.Empty(_registry.Active(s_organization, owner));
        Assert.False(_registry.IsActive(Assert.Single(_registry.Rows).Id));
    }

    [Fact]
    public async Task SignOutAndRevocation_InvalidateThatSessionsDevices()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore store = new();
        IRealtimePublisher realtime = Substitute.For<IRealtimePublisher>();
        IdentitySessionService identity = new(
            store,
            store,
            store,
            new ConnectionAuthThrottle(),
            new MemberPermissionResolver(store, store, store, realtime, time),
            realtime,
            time,
            NullLogger<IdentitySessionService>.Instance,
            _registry, store);

        _ = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "push-organization",
            OrganizationName = "Push Organization",
            OwnerEmail = "owner@push.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        });

        SignInWithPasswordOutcome phone = await SignInAsync(identity, 1UL);
        SignInWithPasswordOutcome tablet = await SignInAsync(identity, 2UL);
        SignInWithPasswordOutcome laptop = await SignInAsync(identity, 3UL);
        Assert.True(phone.Succeeded && tablet.Succeeded && laptop.Succeeded);

        RequestContext phoneCtx = Context(phone.MemberId) with { OrganizationId = phone.OrganizationId, DeviceSessionId = phone.DeviceSessionId };
        RequestContext tabletCtx = phoneCtx with { DeviceSessionId = tablet.DeviceSessionId };
        RequestContext laptopCtx = phoneCtx with { DeviceSessionId = laptop.DeviceSessionId };
        _ = await _service.RegisterAsync(phoneCtx, Command(PushProvider.Fcm, PushPlatform.Android, "phone"));
        _ = await _service.RegisterAsync(tabletCtx, Command(PushProvider.Fcm, PushPlatform.Android, "tablet"));
        _ = await _service.RegisterAsync(laptopCtx, Command(PushProvider.Fcm, PushPlatform.Android, "laptop"));

        // Sign-out of one session only touches that session's devices; rows are kept (invalidated), never deleted.
        await identity.SignOutAsync(phoneCtx, allDevices: false);
        Assert.Equal(2, _registry.Active(phone.OrganizationId, phone.MemberId).Count);
        Assert.Equal(3, _registry.Rows.Count);
        Assert.DoesNotContain(_registry.Active(phone.OrganizationId, phone.MemberId), r => r.Token == "phone");

        // Admin/self revocation of a specific session invalidates that session's devices.
        Assert.Equal(OpStatus.Ok, await identity.RevokeDeviceSessionAsync(phoneCtx, phone.MemberId, tablet.DeviceSessionId));
        Assert.DoesNotContain(_registry.Active(phone.OrganizationId, phone.MemberId), r => r.Token == "tablet");

        // Sign out of all devices invalidates every remaining device of the member.
        await identity.SignOutAsync(laptopCtx, allDevices: true);
        Assert.Empty(_registry.Active(phone.OrganizationId, phone.MemberId));
        Assert.Equal(3, _registry.Rows.Count);
    }

    [Fact]
    public async Task ChangeOwnPassword_RevokingOtherSessions_InvalidatesTheirDevicesOnly()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore store = new();
        IRealtimePublisher realtime = Substitute.For<IRealtimePublisher>();
        MemberAccountService accounts = new(store, store, store, store, realtime, time, new InMemoryStorageObjectStore(), _registry, store);
        IdentitySessionService identity = new(
            store,
            store,
            store,
            new ConnectionAuthThrottle(),
            new MemberPermissionResolver(store, store, store, realtime, time),
            realtime,
            time,
            NullLogger<IdentitySessionService>.Instance,
            _registry, store);
        _ = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "push-organization",
            OrganizationName = "Push Organization",
            OwnerEmail = "owner@push.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        });

        SignInWithPasswordOutcome current = await SignInAsync(identity, 1UL);
        SignInWithPasswordOutcome other = await SignInAsync(identity, 2UL);
        EffectivePermissionSet ownerPermissions = EffectivePermissionSet.FromDefinitions(
            [.. SystemRoleCatalog.CreateSystemRoles(current.OrganizationId, time.GetUtcNow()).Where(r => r.Slug == SystemRoleCatalog.OwnerSlug)]);
        RequestContext currentCtx = Context(current.MemberId) with
        {
            OrganizationId = current.OrganizationId,
            DeviceSessionId = current.DeviceSessionId,
            Permissions = ownerPermissions,
        };
        RequestContext otherCtx = currentCtx with { DeviceSessionId = other.DeviceSessionId };
        _ = await _service.RegisterAsync(currentCtx, Command(PushProvider.Fcm, PushPlatform.Android, "current"));
        _ = await _service.RegisterAsync(otherCtx, Command(PushProvider.Fcm, PushPlatform.Android, "other"));

        (OpStatus status, _) = await accounts.ChangeOwnPasswordAsync(
            currentCtx,
            new ChangeOwnPasswordCommand
            {
                CurrentPassword = "Test-Password-123!",
                NewPassword = "New-Password-456!",
                RevokeOtherSessions = true,
            });

        Assert.Equal(OpStatus.Ok, status);
        PushDeviceRecord remaining = Assert.Single(_registry.Active(current.OrganizationId, current.MemberId));
        Assert.Equal("current", remaining.Token);
        Assert.Equal(2, _registry.Rows.Count);
    }

    private static Task<SignInWithPasswordOutcome> SignInAsync(IdentitySessionService identity, ulong connection)
        => identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = connection,
            OrganizationSlug = "push-organization",
            Email = "owner@push.vn",
            Password = "Test-Password-123!",
            DeviceId = Guid.NewGuid(),
            DeviceName = "Test",
        });

    private static RegisterPushDeviceCommand Command(PushProvider provider, PushPlatform platform, string token) => new()
    {
        Provider = provider,
        Platform = platform,
        Token = token,
        AppId = "com.nx.chat",
    };

    private static RequestContext Context(MemberId member) => new(
        s_organization,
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
