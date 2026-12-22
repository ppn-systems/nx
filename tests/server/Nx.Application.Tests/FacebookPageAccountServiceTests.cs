// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Shared in-memory harness for the Facebook Page service tests.</summary>
internal sealed class FacebookPageHarness
{
    internal static readonly OrganizationId OrganizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    internal static readonly OrganizationId OrganizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    internal static readonly MemberId ManagerA = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    internal static readonly MemberId AgentA = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    internal static readonly MemberId OutsiderA = new(Guid.Parse("01930000-0000-7000-8000-00000000a103"));
    internal static readonly MemberId ManagerB = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));

    internal const string PageId = "123456789";
    internal const string Token = "EAAFAKE.page_token~value-1";
    internal const string PageName = "Shop Page";

    internal FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));

    internal InMemoryIdentityStore Identity { get; } = new();

    internal InMemoryOmnichannelStore Store { get; } = new();

    internal RecordingLogger Logger { get; } = new();

    internal ChaChaPageTokenProtector Protector { get; } = CreateProtector(1);

    internal static ChaChaPageTokenProtector CreateProtector(byte seed)
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(seed + i);
        }

        Assert.True(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(key), out ChaChaPageTokenProtector? protector));
        return protector!;
    }

    internal async Task<OmnichannelService> CreateAsync(bool withProtector = true)
    {
        await this.SeedMemberAsync(OrganizationA, ManagerA, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(OrganizationA, AgentA, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(OrganizationA, OutsiderA, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(OrganizationB, ManagerB, MemberStatus.Active).ConfigureAwait(false);

        return OmnichannelServiceComposer.Create(
            this.Store,
            this.Identity,
            new RecordingOmnichannelRealtimeNotifier(),
            this.Time,
            new InMemoryRoutingStore(this.Store, this.Time),
            withProtector ? this.Protector : null,
            this.Logger);
    }

    internal static RequestContext Ctx(OrganizationId organization, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    internal static RequestContext Manager() => Ctx(OrganizationA, ManagerA, Permissions.OmnichannelChannelAccountManage);

    internal static RequestContext ManagerOfB() => Ctx(OrganizationB, ManagerB, Permissions.OmnichannelChannelAccountManage);

    private Task SeedMemberAsync(OrganizationId organization, MemberId member, MemberStatus status)
        => this.Identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = status,
                CreatedAt = this.Time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = this.Time.GetUtcNow(),
            });

    internal sealed class RecordingLogger : ILogger
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages => [.. this._messages];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this._messages.Add(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (KeyValuePair<string, object?> pair in pairs)
                {
                    this._messages.Add(Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }

            if (exception is not null)
            {
                this._messages.Add(exception.ToString());
            }
        }
    }
}

public sealed class FacebookPageAccountServiceTests
{
    private readonly FacebookPageHarness _h = new();

    [Fact]
    public async Task Connect_NotAnActiveMember_IsUnauthorized_AndStoresNothing()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service
            .ConnectFacebookPageAsync(FacebookPageHarness.Ctx(FacebookPageHarness.OrganizationA, FacebookPageHarness.OutsiderA, Permissions.OmnichannelChannelAccountManage), Guid.Empty, FacebookPageHarness.PageId, FacebookPageHarness.PageName, FacebookPageHarness.Token)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task Connect_WithoutManagePermission_IsForbidden_AndStoresNothing()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service
            .ConnectFacebookPageAsync(FacebookPageHarness.Ctx(FacebookPageHarness.OrganizationA, FacebookPageHarness.AgentA, Permissions.OmnichannelConversationRead), Guid.Empty, FacebookPageHarness.PageId, FacebookPageHarness.PageName, FacebookPageHarness.Token)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task NoProtector_ReturnsUnavailableAndStoresNothing()
    {
        OmnichannelService service = await this._h.CreateAsync(withProtector: false).ConfigureAwait(true);

        OpStatus status = await this.Connect(service).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, status);
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Empty(this._h.Store.Audits);
    }

    [Theory]
    [InlineData("", "Shop", "EAAFAKE.token")]
    [InlineData("12a", "Shop", "EAAFAKE.token")]
    [InlineData("123456789012345678901234567890123", "Shop", "EAAFAKE.token")]
    [InlineData("123456789", "Shop", "")]
    [InlineData("123456789", "Shop", "EAA FAKE")]
    [InlineData("123456789", "Shop", "EAA;FAKE")]
    [InlineData("123456789", "", "EAAFAKE.token")]
    [InlineData("123456789", "line\nbreak", "EAAFAKE.token")]
    public async Task Connect_InvalidInput_IsInvalid_AndStoresNothing(string pageId, string name, string token)
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, pageId, name, token).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task Connect_TokenTooLong_OrNameTooLong_IsInvalid()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, "Shop", new string('a', 513)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, new string('n', 101), FacebookPageHarness.Token).ConfigureAwait(true));
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task Connect_NewPage_CreatesActiveFacebookAccountWithEncryptedMaterial()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));

        ChannelAccountRecord account = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal(ChannelKind.FacebookPage, account.Kind);
        Assert.Equal(ChannelAccountState.Active, account.State);
        Assert.Equal(FacebookPageHarness.PageId, account.ExternalAccountUid);
        Assert.Equal(FacebookPageHarness.PageName, account.DisplayName);
        byte[] blob = (await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, account.Id).ConfigureAwait(true))!;
        Assert.True(this._h.Protector.TryUnprotect(FacebookPageHarness.OrganizationA, account.Id, blob, out string? token));
        Assert.Equal(FacebookPageHarness.Token, token);
        Assert.False(this._h.Protector.TryUnprotect(FacebookPageHarness.OrganizationB, account.Id, blob, out _));
        Assert.True(blob.AsSpan().IndexOf(Encoding.UTF8.GetBytes(FacebookPageHarness.Token)) < 0);
        Assert.Equal(AuditAction.ChannelAccountConnected, Assert.Single(this._h.Store.Audits).Action);
    }

    [Fact]
    public async Task Connect_TokenWithSurroundingWhitespace_IsTrimmedBeforeStoring()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, " 123456789 ", " Shop ", "  " + FacebookPageHarness.Token + "\n").ConfigureAwait(true));

        ChannelAccountRecord account = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal("Shop", account.DisplayName);
        Assert.Equal("123456789", account.ExternalAccountUid);
        byte[] blob = (await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, account.Id).ConfigureAwait(true))!;
        Assert.True(this._h.Protector.TryUnprotect(FacebookPageHarness.OrganizationA, account.Id, blob, out string? token));
        Assert.Equal(FacebookPageHarness.Token, token);
    }

    [Fact]
    public async Task Connect_SamePageAgain_ReusesTheAccountIdAndReplacesTheToken()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));
        ChannelAccountRecord first = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, "Renamed", "EAAFAKE.second").ConfigureAwait(true));

        ChannelAccountRecord second = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("Renamed", second.DisplayName);
        byte[] blob = (await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, second.Id).ConfigureAwait(true))!;
        Assert.True(this._h.Protector.TryUnprotect(FacebookPageHarness.OrganizationA, second.Id, blob, out string? token));
        Assert.Equal("EAAFAKE.second", token);
    }

    [Fact]
    public async Task Connect_NewPage_AuditsConnected()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));

        Assert.Equal(AuditAction.ChannelAccountConnected, Assert.Single(this._h.Store.Audits).Action);
    }

    [Fact]
    public async Task Connect_ExistingPage_AuditsTokenUpdated()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));
        ChannelAccountRecord first = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), first.Id, string.Empty, string.Empty, "EAAFAKE.fourth").ConfigureAwait(true));

        Assert.Equal(2, this._h.Store.Audits.Count);
        Assert.Equal(1, this._h.Store.Audits.Count(static a => a.Action == AuditAction.ChannelAccountTokenUpdated));
        Assert.Equal(1, this._h.Store.Audits.Count(static a => a.Action == AuditAction.ChannelAccountConnected));
    }

    [Fact]
    public async Task Connect_ByChannelAccountId_UpdatesNameAndTokenKeepingPageId()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));
        ChannelAccountRecord first = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), first.Id, string.Empty, string.Empty, "EAAFAKE.third").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), first.Id, "999", "x", "EAAFAKE.third").ConfigureAwait(true));

        ChannelAccountRecord updated = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));
        Assert.Equal(FacebookPageHarness.PageId, updated.ExternalAccountUid);
        Assert.Equal(FacebookPageHarness.PageName, updated.DisplayName);
    }

    [Fact]
    public async Task Connect_ByChannelAccountIdOfAZaloAccount_IsNotFoundAndLeavesItUntouched()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Guid zaloId = Guid.Parse("01930000-0000-7000-8000-00000000a201");
        ChannelAccountRecord zalo = new()
        {
            OrganizationId = FacebookPageHarness.OrganizationA,
            Id = zaloId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            ExternalAccountUid = "zalo-uid",
            State = ChannelAccountState.Active,
            CreatedByMemberId = FacebookPageHarness.ManagerA,
        };
        this._h.Store.SeedAccount(zalo);

        OpStatus status = await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), zaloId, string.Empty, "x", FacebookPageHarness.Token).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Equal(zalo, await this._h.Store.GetChannelAccountAsync(FacebookPageHarness.OrganizationA, zaloId).ConfigureAwait(true));
        Assert.Null(await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, zaloId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Connect_PageConnectedByAnotherOrganization_ReturnsConflict_AndOrganizationBHasNoRowAndNoMaterial()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));

        OpStatus status = await service
            .ConnectFacebookPageAsync(FacebookPageHarness.ManagerOfB(), Guid.Empty, FacebookPageHarness.PageId, "Other", "EAAFAKE.other")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationB).ConfigureAwait(true));
        _ = Assert.Single(this._h.Store.Audits);
    }

    [Fact]
    public async Task Connect_OrganizationComesFromTheContextOnly()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));
        ChannelAccountRecord accountOfA = Assert.Single(await this._h.Store.ListChannelAccountsAsync(FacebookPageHarness.OrganizationA).ConfigureAwait(true));

        OpStatus status = await service
            .ConnectFacebookPageAsync(FacebookPageHarness.ManagerOfB(), accountOfA.Id, string.Empty, "Hijack", "EAAFAKE.hijack")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Equal(FacebookPageHarness.PageName, (await this._h.Store.GetChannelAccountAsync(FacebookPageHarness.OrganizationA, accountOfA.Id).ConfigureAwait(true))!.DisplayName);
        byte[] blob = (await this._h.Store.GetSessionMaterialAsync(FacebookPageHarness.OrganizationA, accountOfA.Id).ConfigureAwait(true))!;
        Assert.True(this._h.Protector.TryUnprotect(FacebookPageHarness.OrganizationA, accountOfA.Id, blob, out string? token));
        Assert.Equal(FacebookPageHarness.Token, token);
    }

    [Fact]
    public async Task ListChannelAccounts_NeverContainsTheToken()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Connect(service).ConfigureAwait(true));

        ListChannelAccountsResult list = await service.ListChannelAccountsAsync(FacebookPageHarness.Manager()).ConfigureAwait(true);

        // The wire mapper (covered over the real socket in FacebookPageConnectWebSocketIntegrationTests) drops the Page id too.
        string dump = string.Join('|', list.Accounts.Select(static a => a.ToString()));
        Assert.DoesNotContain(FacebookPageHarness.Token, dump, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logging_NeverContainsTokenPageIdOrName()
    {
        OmnichannelService service = await this._h.CreateAsync().ConfigureAwait(true);
        const string pageId = "987654321";
        const string name = "Secret Shop Name";
        const string token = "EAAFAKE.secret_value~9";

        Assert.Equal(OpStatus.Ok, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, pageId, name, token).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, "bad id", name, token).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.ConnectFacebookPageAsync(FacebookPageHarness.ManagerOfB(), Guid.Empty, pageId, name, token).ConfigureAwait(true));
        OmnichannelService noKey = OmnichannelServiceComposer.Create(this._h.Store, this._h.Identity, new RecordingOmnichannelRealtimeNotifier(), this._h.Time, new InMemoryRoutingStore(this._h.Store, this._h.Time), null, this._h.Logger);
        Assert.Equal(OpStatus.Unavailable, await noKey.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, pageId, name, token).ConfigureAwait(true));

        Assert.NotEmpty(this._h.Logger.Messages);
        foreach (string message in this._h.Logger.Messages)
        {
            Assert.DoesNotContain(token, message, StringComparison.Ordinal);
            Assert.DoesNotContain(pageId, message, StringComparison.Ordinal);
            Assert.DoesNotContain(name, message, StringComparison.Ordinal);
        }
    }

    private Task<OpStatus> Connect(OmnichannelService service)
        => service.ConnectFacebookPageAsync(FacebookPageHarness.Manager(), Guid.Empty, FacebookPageHarness.PageId, FacebookPageHarness.PageName, FacebookPageHarness.Token);
}
