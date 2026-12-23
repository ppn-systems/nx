// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class OrganizationSettingsScreenTests
{
    private static IOrganizationSettingsSocketClient ClientReturning(OpStatus status, bool enabled)
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        _ = client.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns((status, enabled));
        return client;
    }

    private static OrganizationSettingsScreen Screen(IOrganizationSettingsSocketClient client)
        => new(() => client, static _ => true);

    [Fact]
    public async Task Load_Ok_SetsFlagAndIsLoaded()
    {
        OrganizationSettingsScreen screen = Screen(ClientReturning(OpStatus.Ok, false));

        await screen.LoadAsync();

        Assert.True(screen.IsLoaded);
        Assert.False(screen.ChatReceiptsEnabled);
        Assert.Null(screen.LoadErrorKey);
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Load_Forbidden_SetsForbiddenErrorKey_AndKeepsDefault()
    {
        OrganizationSettingsScreen screen = Screen(ClientReturning(OpStatus.Forbidden, false));

        await screen.LoadAsync();

        Assert.False(screen.IsLoaded);
        Assert.True(screen.ChatReceiptsEnabled);
        Assert.Equal("Error_Forbidden", screen.LoadErrorKey);
    }

    [Fact]
    public async Task Load_TransportFailure_SetsNetworkErrorKey()
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        _ = client.GetOrganizationChatSettingsAsync(Arg.Any<CancellationToken>()).Returns<(OpStatus, bool)>(_ => throw new TimeoutException());
        OrganizationSettingsScreen screen = Screen(client);

        await screen.LoadAsync();

        Assert.Equal(ScreenErrors.Network, screen.LoadErrorKey);
        Assert.False(screen.IsLoaded);
    }

    [Fact]
    public async Task Set_Ok_StoresNewValue_AndCallsClientOnce()
    {
        IOrganizationSettingsSocketClient client = ClientReturning(OpStatus.Ok, true);
        _ = client.SetChatReceiptsEnabledAsync(false, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        OrganizationSettingsScreen screen = Screen(client);
        await screen.LoadAsync();

        bool saved = await screen.SetChatReceiptsAsync(false);

        Assert.True(saved);
        Assert.False(screen.ChatReceiptsEnabled);
        Assert.Null(screen.SaveErrorKey);
        _ = await client.Received(1).SetChatReceiptsEnabledAsync(false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Set_SameValue_DoesNotCallTheClient()
    {
        IOrganizationSettingsSocketClient client = ClientReturning(OpStatus.Ok, true);
        OrganizationSettingsScreen screen = Screen(client);
        await screen.LoadAsync();

        bool saved = await screen.SetChatReceiptsAsync(true);

        Assert.True(saved);
        _ = await client.DidNotReceive().SetChatReceiptsEnabledAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Set_ServerRejects_KeepsOldValue_AndSetsSaveErrorKey()
    {
        IOrganizationSettingsSocketClient client = ClientReturning(OpStatus.Ok, true);
        _ = client.SetChatReceiptsEnabledAsync(false, Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);
        OrganizationSettingsScreen screen = Screen(client);
        await screen.LoadAsync();

        bool saved = await screen.SetChatReceiptsAsync(false);

        Assert.False(saved);
        Assert.True(screen.ChatReceiptsEnabled);
        Assert.Equal("Error_Forbidden", screen.SaveErrorKey);
    }

    [Fact]
    public async Task Set_TransportFailure_KeepsOldValue_AndSetsNetworkSaveErrorKey()
    {
        IOrganizationSettingsSocketClient client = ClientReturning(OpStatus.Ok, true);
        _ = client.SetChatReceiptsEnabledAsync(false, Arg.Any<CancellationToken>()).Returns<OpStatus>(_ => throw new TimeoutException());
        OrganizationSettingsScreen screen = Screen(client);
        await screen.LoadAsync();

        bool saved = await screen.SetChatReceiptsAsync(false);

        Assert.False(saved);
        Assert.True(screen.ChatReceiptsEnabled);
        Assert.Equal(ScreenErrors.Network, screen.SaveErrorKey);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Set_WhileBusy_IgnoresSecondCall()
    {
        IOrganizationSettingsSocketClient client = ClientReturning(OpStatus.Ok, true);
        TaskCompletionSource<OpStatus> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.SetChatReceiptsEnabledAsync(false, Arg.Any<CancellationToken>()).Returns(gate.Task);
        OrganizationSettingsScreen screen = Screen(client);
        await screen.LoadAsync();

        Task<bool> first = screen.SetChatReceiptsAsync(false);
        Assert.True(screen.IsBusy);
        bool second = await screen.SetChatReceiptsAsync(true);
        gate.SetResult(OpStatus.Ok);
        bool firstResult = await first.ConfigureAwait(true);

        Assert.False(second);
        Assert.True(firstResult);
        Assert.False(screen.ChatReceiptsEnabled);
        _ = await client.Received(1).SetChatReceiptsEnabledAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void CanManage_FollowsSettingsManageNode()
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();

        Assert.True(new OrganizationSettingsScreen(() => client, static n => n == AdminPermissions.SettingsManage).CanManage);
        Assert.False(new OrganizationSettingsScreen(() => client, static _ => false).CanManage);
        Assert.Equal("organization.settings.manage", AdminPermissions.SettingsManage);
    }

    [Fact]
    public void NavItem_SettingsShownOnlyWithSettingsManage()
    {
        PermissionSet withNode = new(["organization.unit.manage", AdminPermissions.SettingsManage, AdminPermissions.ChannelAccountManage]);
        PermissionSet without = new([AdminPermissions.UnitManage]);

        string[] shown = [.. NavItem.For(withNode.Has).Select(i => i.Href)];

        Assert.Equal(["overview", "units", "settings", "storage", "channels", "proxies", "sessions"], shown);
        Assert.DoesNotContain(NavItem.For(without.Has), i => i.Href == "settings");
    }

    [Fact]
    public async Task Rename_SendsTheTrimmedName_AndReportsItOnce()
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        _ = client.SetOrganizationNameAsync("Trường Lê Lợi", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        System.Collections.Generic.List<string> renamed = [];
        OrganizationSettingsScreen screen = new(() => client, static _ => true, renamed.Add);

        bool saved = await screen.RenameAsync("  Trường Lê Lợi ");

        Assert.True(saved);
        Assert.Null(screen.NameErrorKey);
        Assert.Equal(["Trường Lê Lợi"], renamed);
    }

    [Theory]
    [InlineData("", 1, "Settings_Name_Required")]
    [InlineData("   ", 1, "Settings_Name_Required")]
    [InlineData("a", 121, "Settings_Name_TooLong")]
    [InlineData("Trường\tA", 1, "Settings_Name_Invalid")]
    [InlineData("Trường \u202EA", 1, "Settings_Name_Invalid")]
    [InlineData("Trường\u2028A", 1, "Settings_Name_Invalid")]
    [InlineData("\u200B", 1, "Settings_Name_Invalid")]
    [InlineData("\u0301", 2, "Settings_Name_Invalid")]
    public async Task Rename_AnUnusableName_IsExplainedWithoutAsking(string text, int times, string key)
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        OrganizationSettingsScreen screen = new(() => client, static _ => true);

        bool saved = await screen.RenameAsync(string.Concat(Enumerable.Repeat(text, times)));

        Assert.False(saved);
        Assert.Equal(key, screen.NameErrorKey);
        Assert.Empty(client.ReceivedCalls());
    }

    [Fact]
    public async Task Rename_ADecomposedVietnameseName_IsSent()
    {
        const string Name = "Tru\u031Bo\u031B\u0300ng Le\u0302 Lo\u031B\u0323i";
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        _ = client.SetOrganizationNameAsync(Name, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        OrganizationSettingsScreen screen = new(() => client, static _ => true);

        Assert.True(await screen.RenameAsync(Name));
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    [InlineData(OpStatus.Invalid, "Settings_Name_Invalid")]
    public async Task Rename_Refused_IsExplained_AndReportsNothing(OpStatus status, string key)
    {
        IOrganizationSettingsSocketClient client = Substitute.For<IOrganizationSettingsSocketClient>();
        _ = client.SetOrganizationNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(status);
        System.Collections.Generic.List<string> renamed = [];
        OrganizationSettingsScreen screen = new(() => client, static _ => true, renamed.Add);

        bool saved = await screen.RenameAsync("Trường A");

        Assert.False(saved);
        Assert.Equal(key, screen.NameErrorKey);
        Assert.Empty(renamed);
    }

    [Fact]
    public void AuditText_KnownActions_IncludeBothChatReceiptsActions()
    {
        Assert.Contains(AuditAction.ChatReceiptsEnabled, AuditText.KnownActions);
        Assert.Contains(AuditAction.ChatReceiptsDisabled, AuditText.KnownActions);
        Assert.Equal("Audit_Sentence_42", AuditText.SentenceKey(AuditAction.ChatReceiptsEnabled));
        Assert.Equal("Audit_Name_43", AuditText.NameKey(AuditAction.ChatReceiptsDisabled));
    }

    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public void Resx_AuditKeys42And43_ExistInBothCultures_WithoutTargetPlaceholder(string file)
    {
        System.Collections.Generic.Dictionary<string, string> map = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);

        foreach (string key in new[] { "Audit_Name_42", "Audit_Name_43", "Audit_Sentence_42", "Audit_Sentence_43" })
        {
            Assert.True(map.TryGetValue(key, out string? text) && !string.IsNullOrWhiteSpace(text), $"{file}: {key} missing or empty");
        }

        Assert.DoesNotContain("{0}", map["Audit_Sentence_42"], StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", map["Audit_Sentence_43"], StringComparison.Ordinal);
    }
}
