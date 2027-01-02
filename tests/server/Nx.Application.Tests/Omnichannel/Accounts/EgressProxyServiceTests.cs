// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Host.Composition;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

public sealed class EgressProxyServiceTests : IDisposable
{
    private const string Password = "PASSWORD-SENTINEL";
    private const string UserName = "USER-SENTINEL";

    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000ea01"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000eb01"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000ea02"));
    private static readonly MemberId s_adminOfB = new(Guid.Parse("01930000-0000-7000-8000-00000000eb02"));
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-00000000ea03");
    private static readonly Guid s_page = Guid.Parse("01930000-0000-7000-8000-00000000ea04");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly ChaChaProxyCredentialProtector _protector = NewProtector();

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task Create_StoresTheProxy_WithCredentialsThatOnlyTheKeyReads()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);

        Guid created = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);
        EgressProxyRecord stored = (await _store.GetEgressProxyAsync(s_organizationA, created).ConfigureAwait(true))!;
        Assert.Equal("proxy.example", stored.Host);
        Assert.DoesNotContain("SENTINEL", New().ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, Encoding.Latin1.GetString(stored.EncryptedCredentials!), StringComparison.Ordinal);
        Assert.DoesNotContain(UserName, Encoding.Latin1.GetString(stored.EncryptedCredentials!), StringComparison.Ordinal);
        Assert.True(_protector.TryUnprotect(s_organizationA, stored.Id, stored.Host, stored.Port, stored.EncryptedCredentials!, out string? userName, out string? password));
        Assert.Equal((UserName, Password), (userName, password));
        // Bound to the organization, the proxy and its address.
        Assert.False(_protector.TryUnprotect(s_organizationB, stored.Id, stored.Host, stored.Port, stored.EncryptedCredentials!, out string? _, out string? _));
        Assert.False(_protector.TryUnprotect(s_organizationA, Guid.CreateVersion7(), stored.Host, stored.Port, stored.EncryptedCredentials!, out string? _, out string? _));
        Assert.False(_protector.TryUnprotect(s_organizationA, stored.Id, "other.example", stored.Port, stored.EncryptedCredentials!, out string? _, out string? _));
        Assert.False(_protector.TryUnprotect(s_organizationA, stored.Id, stored.Host, stored.Port + 1, stored.EncryptedCredentials!, out string? _, out string? _));
        using ChaChaProxyCredentialProtector other = NewProtector();
        Assert.False(other.TryUnprotect(s_organizationA, stored.Id, stored.Host, stored.Port, stored.EncryptedCredentials!, out string? _, out string? _));
    }

    [Fact]
    public async Task WithoutAKey_AProxyWithoutCredentialsWorks_AndSavingCredentialsIsUnavailable()
    {
        EgressProxyService service = await this.CreateAsync(null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, await service.UpsertAsync(Admin(), New()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpsertAsync(Admin(), New() with { UserName = string.Empty, Password = string.Empty }).ConfigureAwait(true));
        ListEgressProxiesResult list = await service.ListAsync(Admin()).ConfigureAwait(true);
        Assert.False(list.CanStoreCredentials);
        _ = Assert.Single(list.Proxies);
    }

    [Fact]
    public async Task List_TellsTheServersCountry_OnlyToAMemberWhoMayManageAccounts()
    {
        _ = await this.CreateAsync(_protector).ConfigureAwait(true);
        EgressProxyService service = new(_store, _store, _protector, new CallerAccessGuard(_identity, _store), _time, "US");

        ListEgressProxiesResult allowed = await service.ListAsync(Admin()).ConfigureAwait(true);
        ListEgressProxiesResult refused = await service.ListAsync(Context(s_organizationA, s_admin)).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, "US"), (allowed.Status, allowed.ServerCountry));
        Assert.NotEqual(OpStatus.Ok, refused.Status);
        Assert.Equal(string.Empty, refused.ServerCountry);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("kind")]
    [InlineData("host-url")]
    [InlineData("host-port")]
    [InlineData("port")]
    [InlineData("user-only")]
    [InlineData("colon")]
    [InlineData("long")]
    [InlineData("control")]
    public async Task InvalidInput_IsRefused(string what)
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        UpsertEgressProxyCommand command = what switch
        {
            "name" => New() with { Name = "   " },
            "kind" => New() with { Kind = EgressProxyKind.Unspecified },
            "host-url" => New() with { Host = "http://proxy.example" },
            "host-port" => New() with { Host = "proxy.example:8080" },
            "port" => New() with { Port = 65536 },
            "user-only" => New() with { Password = string.Empty },
            "colon" => New() with { UserName = "a:b" },
            "long" => New() with { Password = new string('p', 256) },
            _ => New() with { UserName = "a\r\nb" },
        };

        Assert.Equal(OpStatus.Invalid, await service.UpsertAsync(Admin(), command).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChangingTheAddress_NeedsTheCredentialsAgain_OrRemovesThem()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);
        UpsertEgressProxyCommand keep = New() with { ProxyId = id, UserName = string.Empty, Password = string.Empty };

        Assert.Equal(OpStatus.Invalid, await service.UpsertAsync(Admin(), keep with { Host = "other.example" }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpsertAsync(Admin(), keep with { Port = 9000 }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpsertAsync(Admin(), keep with { Kind = EgressProxyKind.Socks5 }).ConfigureAwait(true));

        // A rename keeps the credentials and the revision.
        Assert.Equal(OpStatus.Ok, await service.UpsertAsync(Admin(), keep with { Name = "Renamed" }).ConfigureAwait(true));
        EgressProxyRecord renamed = (await _store.GetEgressProxyAsync(s_organizationA, id).ConfigureAwait(true))!;
        Assert.Equal(1, renamed.Revision);
        Assert.NotNull(renamed.EncryptedCredentials);

        Assert.Equal(OpStatus.Ok, await service.UpsertAsync(Admin(), keep with { Host = "other.example", RemoveCredentials = true }).ConfigureAwait(true));
        EgressProxyRecord moved = (await _store.GetEgressProxyAsync(s_organizationA, id).ConfigureAwait(true))!;
        Assert.Equal(2, moved.Revision);
        Assert.Null(moved.EncryptedCredentials);
    }

    [Fact]
    public async Task MemberWithoutThePermission_IsRefusedEveryOperation()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);
        RequestContext context = Context(s_organizationA, s_admin, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Forbidden, (await service.ListAsync(context).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.UpsertAsync(context, New()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(context, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.AssignAsync(context, s_zalo, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.CheckAsync(context, id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task AnotherOrganization_SeesAndChangesNothing()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);
        RequestContext other = Context(s_organizationB, s_adminOfB, Permissions.OmnichannelChannelAccountManage);

        Assert.Empty((await service.ListAsync(other).ConfigureAwait(true)).Proxies);
        Assert.Equal(OpStatus.NotFound, await service.UpsertAsync(other, New() with { ProxyId = id }).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(other, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.AssignAsync(other, s_zalo, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.CheckAsync(other, id).ConfigureAwait(true));
        Assert.NotNull(await _store.GetEgressProxyAsync(s_organizationA, id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task ProxyInUse_IsNotDeleted_AndAPlatformWithoutSupportTakesNone()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.AssignAsync(Admin(), s_page, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.AssignAsync(Admin(), s_zalo, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(Admin(), id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.AssignAsync(Admin(), s_zalo, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(Admin(), id).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheHundredAndFirstProxy_IsRefused()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        for (int i = 0; i < EgressProxyRules.MaxPerOrganization; i++)
        {
            Assert.Equal(OpStatus.Ok, await service.UpsertAsync(Admin(), New()).ConfigureAwait(true));
        }

        Assert.Equal(OpStatus.Conflict, await service.UpsertAsync(Admin(), New()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Check_QueuesOneCommandThatHoldsOnlyTheProxyId_AndTheAuditRowsHoldNoAddressOrSecret()
    {
        EgressProxyService service = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(service, Admin()).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.AssignAsync(Admin(), s_zalo, id).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.CheckAsync(Admin(), id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.CheckAsync(Admin(), id).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.CheckProxy, command.Kind);
        Assert.Null(command.ChannelAccountId);
        Assert.Equal("{\"proxyId\":\"" + id.ToString("D") + "\"}", command.PayloadJson);
        Assert.Equal(new EgressProxyCommandRequest(id), JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.EgressProxyCommandRequest));
        string audit = string.Join('\n', _store.Audits.Select(static a => a.ToString()));
        Assert.DoesNotContain("SENTINEL", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("proxy.example", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("Office", audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QrSignIn_OfANewAccount_StoresTheChosenProxyIdOnTheCommand()
    {
        EgressProxyService proxies = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(proxies, Admin()).ConfigureAwait(true);

        OpStatus status = (await this.Accounts().Accounts.StartQrLoginAsync(Admin(), ChannelKind.ZaloPersonal, Guid.Empty, id).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, status);
        string payload = Assert.Single(_store.Commands).PayloadJson;
        Assert.Equal("{\"tosWarningVersion\":5,\"proxyId\":\"" + id.ToString("D") + "\"}", payload);
        Assert.Equal(new BeginLoginRequest(5, id), JsonSerializer.Deserialize(payload, ConnectorCommandJsonContext.Default.BeginLoginRequest));
    }

    [Fact]
    public async Task QrSignIn_RefusesAProxyTheOrganizationDoesNotHave_APage_AndAnotherProxyForAnExistingAccount()
    {
        EgressProxyService proxies = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid own = await CreateProxyAsync(proxies, Admin()).ConfigureAwait(true);
        Guid other = await CreateProxyAsync(proxies, Admin()).ConfigureAwait(true);
        RequestContext ofB = Context(s_organizationB, s_adminOfB, Permissions.OmnichannelChannelAccountManage);
        Guid foreign = await CreateProxyAsync(proxies, ofB).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await proxies.AssignAsync(Admin(), s_zalo, own).ConfigureAwait(true));
        OmnichannelServices service = this.Accounts();

        async Task<OpStatus> Start(ChannelKind kind, Guid accountId, Guid proxyId)
            => (await service.Accounts.StartQrLoginAsync(Admin(), kind, accountId, proxyId).ConfigureAwait(false)).Status;

        Assert.Equal(OpStatus.NotFound, await Start(ChannelKind.ZaloPersonal, Guid.Empty, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await Start(ChannelKind.ZaloPersonal, Guid.Empty, foreign).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await Start(ChannelKind.FacebookPage, Guid.Empty, own).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await Start(ChannelKind.ZaloPersonal, s_zalo, other).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
        Assert.Equal(OpStatus.Ok, await Start(ChannelKind.ZaloPersonal, s_zalo, own).ConfigureAwait(true));
    }

    [Fact]
    public async Task AccountList_NamesTheProxyToManagersOnly()
    {
        EgressProxyService proxies = await this.CreateAsync(_protector).ConfigureAwait(true);
        Guid id = await CreateProxyAsync(proxies, Admin()).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await proxies.AssignAsync(Admin(), s_zalo, id).ConfigureAwait(true));
        OmnichannelServices service = this.Accounts();
        RequestContext reader = Context(s_organizationA, s_admin, Permissions.OmnichannelConversationRead);

        RequestContext manager = Context(s_organizationA, s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelChannelAccountManage);

        Assert.Contains((await service.Accounts.ListChannelAccountsAsync(manager).ConfigureAwait(true)).Accounts, a => a.EgressProxyId == id);
        Assert.All((await service.Accounts.ListChannelAccountsAsync(reader).ConfigureAwait(true)).Accounts, static a => Assert.Null(a.EgressProxyId));
    }

    // The upsert answers its status alone, so the new proxy is the one the list did not hold before.
    private static async Task<Guid> CreateProxyAsync(EgressProxyService service, RequestContext context)
    {
        HashSet<Guid> before = [.. (await service.ListAsync(context).ConfigureAwait(false)).Proxies.Select(static p => p.Proxy.Id)];
        Assert.Equal(OpStatus.Ok, await service.UpsertAsync(context, New()).ConfigureAwait(false));
        ListEgressProxiesResult after = await service.ListAsync(context).ConfigureAwait(false);
        return Assert.Single(after.Proxies, p => !before.Contains(p.Proxy.Id)).Proxy.Id;
    }

    private OmnichannelServices Accounts()
        => OmnichannelServiceComposer.Create(_store, _identity, new RecordingOmnichannelRealtimeNotifier(), _time, new InMemoryRoutingStore(_store, _time));

    private static ChaChaProxyCredentialProtector NewProtector()
        => ChaChaProxyCredentialProtector.TryCreate(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), out ChaChaProxyCredentialProtector? protector)
            ? protector!
            : throw new InvalidOperationException("The test key was refused.");

    private static UpsertEgressProxyCommand New()
        => new(Guid.Empty, "Office", EgressProxyKind.Http, "Proxy.Example", 8080, UserName, Password, false);

    private static RequestContext Admin() => Context(s_organizationA, s_admin, Permissions.OmnichannelChannelAccountManage);

    private static RequestContext Context(OrganizationId organization, MemberId member, params string[] permissions)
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

    private async Task<EgressProxyService> CreateAsync(ChaChaProxyCredentialProtector? protector)
    {
        foreach ((OrganizationId organization, MemberId member) in new[] { (s_organizationA, s_admin), (s_organizationB, s_adminOfB) })
        {
            await _identity.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = member,
                    DisplayName = "Member",
                    EmailNormalized = $"{member.Value:N}@example.test",
                    PasswordHash = "unused",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    CreatedAt = _time.GetUtcNow(),
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = organization,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = member,
                    TargetMemberId = member,
                    Action = Contracts.Identity.Audit.AuditAction.MemberProvisioned,
                    CreatedAt = _time.GetUtcNow(),
                }).ConfigureAwait(false);
        }

        this.SeedAccount(s_zalo, ChannelKind.ZaloPersonal);
        this.SeedAccount(s_page, ChannelKind.FacebookPage);
        return new EgressProxyService(_store, _store, protector, new CallerAccessGuard(_identity, _store), _time);
    }

    private void SeedAccount(Guid id, ChannelKind kind)
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = id,
            Kind = kind,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
}
