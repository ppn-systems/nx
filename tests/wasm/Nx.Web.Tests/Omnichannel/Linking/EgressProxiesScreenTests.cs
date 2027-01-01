// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

public sealed class EgressProxiesScreenTests
{
    private const string Secret = "Sentinel-Pass-9";

    private sealed class Rights
    {
        public bool Manage { get; set; } = true;
    }

    private sealed class Harness : IDisposable
    {
        public Harness(bool canStore = true, bool permitted = true)
        {
            this.CanStore = canStore;
            this.Client = this.NewClient();
            this.Current = this.Client;
            this.Screen = new EgressProxiesScreen(
                () => this.Current,
                node => permitted && this.Rights.Manage && node == AdminPermissions.ChannelAccountManage,
                this.Time);
        }

        public bool CanStore { get; }

        public Rights Rights { get; } = new();

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero));

        public List<EgressProxySnapshot> Stored { get; } = [];

        public List<EgressProxyDraft> Sent { get; } = [];

        public OpStatus UpsertStatus { get; set; } = OpStatus.Ok;

        public OpStatus DeleteStatus { get; set; } = OpStatus.Ok;

        public OpStatus CheckStatus { get; set; } = OpStatus.Ok;

        public int Lists { get; private set; }

        public IChannelAccountSocketClient Client { get; }

        public IChannelAccountSocketClient? Current { get; set; }

        public EgressProxiesScreen Screen { get; }

        public IChannelAccountSocketClient NewClient()
        {
            IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
            _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                this.Lists++;
                return Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [.. this.Stored], this.CanStore));
            });
            _ = client.UpsertEgressProxyAsync(Arg.Any<EgressProxyDraft>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                this.Sent.Add(call.Arg<EgressProxyDraft>());
                return Task.FromResult(new UpsertEgressProxyOutcome(this.UpsertStatus));
            });
            _ = client.DeleteEgressProxyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(this.DeleteStatus));
            _ = client.CheckEgressProxyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(this.CheckStatus));
            return client;
        }

        public EgressProxySnapshot Add(string name = "Office", bool credentials = false, int accounts = 0, long checkedAt = 0)
        {
            EgressProxySnapshot proxy = new(
                Guid.CreateVersion7(), name, EgressProxyKind.Http, "proxy.example.com", 8080, credentials, checkedAt, EgressProxyCheckOutcome.None, accounts);
            this.Stored.Add(proxy);
            return proxy;
        }

        public void Finish(EgressProxyCheckOutcome outcome)
            => this.Stored[0] = this.Stored[0] with { LastCheckOutcome = outcome, LastCheckedAtUnixMs = this.Time.GetUtcNow().ToUnixTimeMilliseconds() };

        public ProxyDraft Fill(string line = "203.0.113.7:3128:lan:" + Secret, string name = "New")
        {
            this.Screen.OpenCreate();
            ProxyDraft draft = this.Screen.Draft!;
            draft.TypeHost(line);
            draft.Name = name;
            return draft;
        }

        public void Dispose() => this.Screen.Dispose();
    }

    [Fact]
    public async Task WithoutThePermission_NothingIsReadOrChanged()
    {
        using Harness h = new(permitted: false);
        EgressProxySnapshot proxy = h.Add();

        await h.Screen.LoadAsync();
        h.Screen.OpenCreate();
        h.Screen.OpenEdit(proxy);
        await h.Screen.CheckAsync(proxy);
        h.Screen.RequestDelete(proxy);
        bool deleted = await h.Screen.ConfirmDeleteAsync();

        Assert.False(h.Screen.CanManage);
        Assert.False(deleted);
        Assert.Null(h.Screen.Draft);
        Assert.Empty(h.Client.ReceivedCalls());
        Assert.DoesNotContain(NavItem.For(new PermissionSet([AdminPermissions.ConversationRead, AdminPermissions.MemberRead]).Has), static i => i.Href == "proxies");
        Assert.Contains(NavItem.For(new PermissionSet([AdminPermissions.ChannelAccountManage]).Has), static i => i.Href == "proxies");
    }

    [Fact]
    public async Task LosingThePermission_ClosesTheFormAndTheDeleteQuestion()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        ProxyDraft draft = h.Fill();
        h.Screen.RequestDelete(proxy);

        h.Rights.Manage = false;
        h.Screen.SyncConnection();

        Assert.Null(h.Screen.Draft);
        Assert.Null(h.Screen.PendingDelete);
        Assert.Equal(string.Empty, draft.Password);
    }

    [Theory]
    [InlineData(OpStatus.Invalid)]
    [InlineData(OpStatus.Conflict)]
    public async Task Save_OfAProxyMovedMeanwhile_SaysSoAndShowsWhatIsStored(OpStatus status)
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add(credentials: true);
        await h.Screen.LoadAsync();
        h.Screen.OpenEdit(proxy);
        h.Screen.Draft!.Name = "Renamed";
        h.UpsertStatus = status;
        h.Stored[0] = proxy with { Host = "moved.example.com", Port = 9090 };

        Assert.False(await h.Screen.SaveAsync());

        Assert.Equal("Proxy_Error_Changed", h.Screen.EditorErrorKey);
        Assert.Equal(("moved.example.com", "9090", "Office"), (h.Screen.Draft!.Host, h.Screen.Draft.Port, h.Screen.Draft.Name));
    }

    [Fact]
    public async Task Save_RefusedForAnUnchangedProxy_KeepsWhatWasTyped()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        h.Screen.OpenEdit(proxy);
        h.Screen.Draft!.Name = "Renamed";
        h.UpsertStatus = OpStatus.Invalid;

        Assert.False(await h.Screen.SaveAsync());

        Assert.Equal(("Error_Invalid", "Renamed"), (h.Screen.EditorErrorKey, h.Screen.Draft!.Name));
    }

    [Fact]
    public async Task Load_SendsOneRequest()
    {
        using Harness h = new();
        _ = h.Add();

        await h.Screen.LoadAsync();

        _ = Assert.Single(h.Client.ReceivedCalls());
        _ = Assert.Single(h.Screen.Rows);
        Assert.True(h.Screen.CanStoreCredentials);
    }

    [Fact]
    public async Task Create_FromAPastedLine_SendsItAndForgetsThePasswordBeforeTheReply()
    {
        using Harness h = new();
        await h.Screen.LoadAsync();
        ProxyDraft draft = h.Fill();
        TaskCompletionSource<UpsertEgressProxyOutcome> reply = new();
        _ = h.Client.UpsertEgressProxyAsync(Arg.Any<EgressProxyDraft>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            h.Sent.Add(call.Arg<EgressProxyDraft>());
            return reply.Task;
        });

        Task<bool> saving = h.Screen.SaveAsync();

        Assert.Equal(string.Empty, draft.Password);
        EgressProxyDraft sent = Assert.Single(h.Sent);
        Assert.Equal(("203.0.113.7", 3128, "lan", Secret, false), (sent.Host, sent.Port, sent.UserName, sent.Password, sent.RemoveCredentials));

        reply.SetResult(new UpsertEgressProxyOutcome(OpStatus.Ok));
        Assert.True(await saving.ConfigureAwait(true));
        Assert.Null(h.Screen.Draft);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Proxy_Error_Limit")]
    [InlineData(OpStatus.Unavailable, "Proxy_Error_NoKey")]
    [InlineData(OpStatus.Invalid, "Error_Invalid")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Create_Refused_KeepsTheFormWithoutThePassword(OpStatus status, string key)
    {
        using Harness h = new();
        await h.Screen.LoadAsync();
        ProxyDraft draft = h.Fill();
        h.UpsertStatus = status;

        bool saved = await h.Screen.SaveAsync();

        Assert.False(saved);
        Assert.Same(draft, h.Screen.Draft);
        Assert.Equal(key, h.Screen.EditorErrorKey);
        Assert.Equal(string.Empty, draft.Password);
        Assert.True(draft.PasswordDropped);

        // Sending again without typing it would store a proxy without its password.
        Assert.False(await h.Screen.SaveAsync());
        Assert.Equal("Proxy_Error_Credentials", h.Screen.EditorErrorKey);
        _ = Assert.Single(h.Sent);
    }

    [Fact]
    public async Task Close_And_Dispose_ForgetThePassword()
    {
        using Harness h = new();
        await h.Screen.LoadAsync();
        ProxyDraft closed = h.Fill();

        h.Screen.CloseEditor();

        Assert.Equal(string.Empty, closed.Password);
        Assert.Null(h.Screen.Draft);

        ProxyDraft left = h.Fill();
        h.Screen.Dispose();
        Assert.Equal(string.Empty, left.Password);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReplacedConnection_ForgetsThePassword(bool gone)
    {
        using Harness h = new();
        await h.Screen.LoadAsync();
        ProxyDraft draft = h.Fill();

        h.Current = gone ? null : h.NewClient();
        h.Screen.SyncConnection();

        Assert.Equal(string.Empty, draft.Password);
        Assert.Same(draft, h.Screen.Draft);
        Assert.Equal("lan", draft.UserName);
    }

    [Fact]
    public async Task AReplacedConnection_ForgetsAWholeLineThatCouldNotBeRead()
    {
        using Harness h = new();
        await h.Screen.LoadAsync();
        ProxyDraft draft = h.Fill("http://lan:" + Secret + "@proxy.example.com:99999");

        h.Current = h.NewClient();
        h.Screen.SyncConnection();

        Assert.DoesNotContain(Secret, draft.Host, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "proxy.example.com", "8080", "", "", "Proxy_Error_Name")]
    [InlineData("A", "", "8080", "", "", "Proxy_Error_Host")]
    [InlineData("A", "proxy example", "8080", "", "", "Proxy_Error_Host")]
    [InlineData("A", "proxy.example.com", "", "", "", "Proxy_Error_Port")]
    [InlineData("A", "proxy.example.com", "70000", "", "", "Proxy_Error_Port")]
    [InlineData("A", "proxy.example.com", "8080", "lan", "", "Proxy_Error_Credentials")]
    [InlineData("A", "proxy.example.com", "8080", "", "x", "Proxy_Error_Credentials")]
    [InlineData("A", "proxy.example.com", "8080", "a:b", "x", "Proxy_Error_Credentials")]
    [InlineData("office", "proxy.example.com", "8080", "", "", "Proxy_Error_NameTaken")]
    public async Task Save_AnIncompleteForm_SendsNothing(string name, string host, string port, string user, string password, string key)
    {
        using Harness h = new();
        _ = h.Add("Office");
        await h.Screen.LoadAsync();
        h.Screen.OpenCreate();
        ProxyDraft draft = h.Screen.Draft!;
        draft.Name = name;
        draft.TypeHost(host);
        draft.Port = port;
        draft.UserName = user;
        draft.Password = password;

        Assert.False(await h.Screen.SaveAsync());

        Assert.Equal(key, h.Screen.EditorErrorKey);
        Assert.Empty(h.Sent);
    }

    [Theory]
    [InlineData("host")]
    [InlineData("port")]
    [InlineData("kind")]
    public async Task Edit_ChangedAddressWithAStoredPassword_AsksForItAgainBeforeSending(string what)
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add(credentials: true);
        await h.Screen.LoadAsync();
        h.Screen.OpenEdit(proxy);
        ProxyDraft draft = h.Screen.Draft!;
        Assert.False(draft.ShowsCredentialFields);

        switch (what)
        {
            case "host":
                draft.TypeHost("other.example.com");
                break;
            case "port":
                draft.Port = "9090";
                break;
            default:
                draft.Kind = EgressProxyKind.Socks5;
                break;
        }

        Assert.True(draft.MustRetype);
        Assert.True(draft.ShowsCredentialFields);
        Assert.False(await h.Screen.SaveAsync());
        Assert.Equal("Proxy_Error_Retype", h.Screen.EditorErrorKey);
        Assert.Empty(h.Sent);

        draft.UserName = "lan";
        draft.Password = Secret;
        Assert.True(await h.Screen.SaveAsync());
        Assert.Equal(Secret, Assert.Single(h.Sent).Password);
    }

    [Fact]
    public async Task Edit_RenameOnly_SendsNoCredentials()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add(credentials: true);
        await h.Screen.LoadAsync();
        h.Screen.OpenEdit(proxy);
        h.Screen.Draft!.Name = "Renamed";

        Assert.True(await h.Screen.SaveAsync());

        EgressProxyDraft sent = Assert.Single(h.Sent);
        Assert.Equal((proxy.ProxyId, "Renamed", string.Empty, string.Empty, false), (sent.ProxyId, sent.Name, sent.UserName, sent.Password, sent.RemoveCredentials));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Edit_RemoveThePassword_SaysSo_AlsoWithoutAKeyOnTheServer(bool canStore)
    {
        using Harness h = new(canStore);
        EgressProxySnapshot proxy = h.Add(credentials: true);
        await h.Screen.LoadAsync();
        h.Screen.OpenEdit(proxy);
        h.Screen.Draft!.Port = "9090";
        h.Screen.Draft.SetMode(ProxyCredentialMode.Remove);

        Assert.False(h.Screen.Draft.ShowsCredentialFields);
        Assert.True(await h.Screen.SaveAsync());

        EgressProxyDraft sent = Assert.Single(h.Sent);
        Assert.True(sent.RemoveCredentials);
        Assert.Equal(string.Empty, sent.UserName);
    }

    [Fact]
    public async Task WithoutAKeyOnTheServer_APastedPasswordIsNotKept()
    {
        using Harness h = new(canStore: false);
        await h.Screen.LoadAsync();

        ProxyDraft draft = h.Fill();

        Assert.Equal((string.Empty, string.Empty, "Proxy_Paste_NoKey"), (draft.UserName, draft.Password, draft.PasteNoteKey));
        Assert.Equal(("203.0.113.7", "3128"), (draft.Host, draft.Port));
        Assert.True(await h.Screen.SaveAsync());
        Assert.Equal(string.Empty, Assert.Single(h.Sent).Password);
    }

    [Fact]
    public void Typing_DoesNotTakeTheLineApartBeforeTheBoxIsLeft()
    {
        ProxyDraft draft = new(null, canStoreCredentials: true);
        foreach (char c in "proxy:80")
        {
            draft.TypeHost(draft.Host + c);
        }

        Assert.Equal(("proxy:80", string.Empty), (draft.Host, draft.Port));
        draft.CommitHost();
        Assert.Equal(("proxy", "80"), (draft.Host, draft.Port));
    }

    [Fact]
    public async Task Delete_OfAProxyInUse_IsNotSent()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add(accounts: 2);
        await h.Screen.LoadAsync();
        h.Screen.RequestDelete(proxy);

        Assert.False(await h.Screen.ConfirmDeleteAsync());

        _ = await h.Client.DidNotReceive().DeleteEgressProxyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal(2, h.Screen.PendingDelete!.AccountCount);
    }

    [Fact]
    public async Task Delete_RefusedByTheServer_ExplainsAndShowsTheNewCount()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        h.Screen.RequestDelete(proxy);
        h.DeleteStatus = OpStatus.Conflict;
        h.Stored[0] = proxy with { AccountCount = 1 };

        Assert.False(await h.Screen.ConfirmDeleteAsync());

        Assert.Equal("Proxy_Error_InUse", h.Screen.DeleteErrorKey);
        Assert.Equal(1, h.Screen.PendingDelete!.AccountCount);
    }

    [Fact]
    public async Task TheLimitOf100_StopsTheNewForm()
    {
        using Harness h = new();
        for (int i = 0; i < EgressProxiesScreen.MaxProxies; i++)
        {
            _ = h.Add("P" + i);
        }

        await h.Screen.LoadAsync();
        h.Screen.OpenCreate();

        Assert.True(h.Screen.IsFull);
        Assert.Null(h.Screen.Draft);
    }

    [Theory]
    [InlineData(EgressProxyCheckOutcome.Works, "Proxy_Check_Works_Short")]
    [InlineData(EgressProxyCheckOutcome.Unreachable, "Proxy_Check_Unreachable_Short")]
    [InlineData(EgressProxyCheckOutcome.CredentialsRefused, "Proxy_Check_Credentials_Short")]
    [InlineData(EgressProxyCheckOutcome.AddressNotAllowed, "Proxy_Check_Address_Short")]
    [InlineData(EgressProxyCheckOutcome.ProviderUnreachable, "Proxy_Check_Provider_Short")]
    public async Task Check_ReadsAgainWithGrowingPauses_UntilTheResultIsThere(EgressProxyCheckOutcome outcome, string key)
    {
        using Harness h = new();
        _ = h.Add();
        await h.Screen.LoadAsync();

        await h.Screen.CheckAsync(h.Screen.Rows[0]);
        Assert.Equal(ProxyCheckProgress.Running, h.Screen.CheckOf(h.Stored[0].ProxyId));
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(2, h.Lists);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(2, h.Lists);
        h.Finish(outcome);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(3, h.Lists);
        Assert.Equal(ProxyCheckProgress.None, h.Screen.CheckOf(h.Stored[0].ProxyId));
        Assert.Equal(key, EgressProxiesScreen.Outcome(h.Screen.Rows[0].LastCheckOutcome).LabelKey);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(3, h.Lists);
    }

    [Fact]
    public async Task Check_ThatNeverEnds_StopsAfterAMinute()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add(checkedAt: 1_000);
        await h.Screen.LoadAsync();

        await h.Screen.CheckAsync(proxy);
        for (int second = 0; second < 59; second++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(ProxyCheckProgress.Running, h.Screen.CheckOf(proxy.ProxyId));
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(ProxyCheckProgress.NoAnswer, h.Screen.CheckOf(proxy.ProxyId));
        Assert.Equal(7, h.Lists);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(7, h.Lists);
    }

    [Fact]
    public async Task Check_AlreadyRunningOnTheServer_IsWaitedFor()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        h.CheckStatus = OpStatus.Conflict;

        await h.Screen.CheckAsync(proxy);

        Assert.Equal(ProxyCheckProgress.Running, h.Screen.CheckOf(proxy.ProxyId));
        Assert.Null(h.Screen.CheckErrorKey);
    }

    [Fact]
    public async Task Check_Refused_ShowsWhyAndWaitsForNothing()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        h.CheckStatus = OpStatus.RateLimited;

        await h.Screen.CheckAsync(proxy);

        Assert.Equal("Error_RateLimited", h.Screen.CheckErrorKey);
        Assert.Equal(ProxyCheckProgress.None, h.Screen.CheckOf(proxy.ProxyId));
    }

    [Fact]
    public async Task Check_LeavingThePage_StopsReading()
    {
        using Harness h = new();
        EgressProxySnapshot proxy = h.Add();
        await h.Screen.LoadAsync();
        await h.Screen.CheckAsync(proxy);

        h.Screen.Dispose();
        h.Time.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(1, h.Lists);
    }

    [Fact]
    public async Task Check_AcrossAReconnect_GoesOnOverTheNewConnection()
    {
        using Harness h = new();
        _ = h.Add();
        await h.Screen.LoadAsync();
        await h.Screen.CheckAsync(h.Screen.Rows[0]);

        h.Current = null;
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, h.Lists);
        IChannelAccountSocketClient next = h.NewClient();
        h.Current = next;
        h.Finish(EgressProxyCheckOutcome.Works);
        h.Time.Advance(TimeSpan.FromSeconds(3));

        _ = await next.Received(1).ListEgressProxiesAsync(Arg.Any<CancellationToken>());
        Assert.Equal(ProxyCheckProgress.None, h.Screen.CheckOf(h.Stored[0].ProxyId));
        Assert.Equal(EgressProxyCheckOutcome.Works, h.Screen.Rows.Single().LastCheckOutcome);
    }
}
