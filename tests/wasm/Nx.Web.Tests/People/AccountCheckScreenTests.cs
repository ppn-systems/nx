// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>The choice of the member list that finds the accounts needing a look.</summary>
public sealed class AccountCheckScreenTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static long At(TimeSpan fromNow) => (s_now + fromNow).ToUnixTimeMilliseconds();

    private static long Ago(int days, long extraMs = 0) => At(TimeSpan.FromDays(-days)) - extraMs;

    private static RoleGrantWire Grant(string slug, long endsAt = 0) => new() { Slug = slug, ExpiresAtUnixMs = endsAt };

    private static FakeMembers Fake() => new() { Time = new FakeTimeProvider(s_now) };

    private static string[] Names(MembersScreen screen) => [.. screen.Visible.Select(static m => m.DisplayName)];

    // The administrator of the fake has never signed in, so it is "not yet in" too.
    private static async Task<string[]> ShownAsync(FakeMembers fake, AccountCheck check)
    {
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        screen.Check = check;
        return Names(screen);
    }

    [Fact]
    public async Task All_IsTheDefault_AndLeavesNoneOut()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Binh", MemberStatus.Disabled);
        _ = fake.Account(string.Empty, MemberStatus.Disabled);

        MembersScreen screen = await fake.ScreenAsync();

        Assert.Equal(AccountCheck.All, screen.Check);
        Assert.Equal(["Admin", "Binh", string.Empty], Names(screen));
    }

    [Fact]
    public async Task NotYetIn_IsNeverSignedInOrTemporaryPassword_OfEnabledAccounts()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Never", MemberStatus.Invited);
        _ = fake.Account("Temporary", lastSeen: Ago(1), mustChange: true);
        _ = fake.Account("In", lastSeen: 1);
        _ = fake.Account("Locked", MemberStatus.Disabled, mustChange: true);
        _ = fake.Account(string.Empty, MemberStatus.Disabled);

        Assert.Equal(["Admin", "Never", "Temporary"], await ShownAsync(fake, AccountCheck.NotYetIn));
    }

    [Theory]
    [InlineData(AccountCheck.Unseen30Days, 30)]
    [InlineData(AccountCheck.Unseen90Days, 90)]
    public async Task Unseen_StartsPastTheLimit_AndListsTheLongestUnseenFirst(AccountCheck check, int days)
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Within", lastSeen: Ago(days, -1));
        _ = fake.Account("Limit", lastSeen: Ago(days));
        _ = fake.Account("Past", lastSeen: Ago(days, 1));
        _ = fake.Account("Longest", MemberStatus.Invited, lastSeen: Ago(400));
        _ = fake.Account("Never");
        _ = fake.Account("Locked", MemberStatus.Disabled, lastSeen: Ago(400));
        _ = fake.Account(string.Empty, MemberStatus.Disabled, lastSeen: Ago(400));

        Assert.Equal(["Longest", "Past"], await ShownAsync(fake, check));
    }

    [Theory]
    [InlineData(AccountCheck.Unseen30Days)]
    [InlineData(AccountCheck.Unseen90Days)]
    public async Task Unseen_LeavesOutAnAccountWithALiveSession(AccountCheck check)
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Connected", lastSeen: Ago(400), sessions: 1);
        _ = fake.Account("Gone", lastSeen: Ago(400));

        Assert.Equal(["Gone"], await ShownAsync(fake, check));
    }

    [Fact]
    public async Task Unseen_LeavingTheChoice_RestoresTheOrderOfTheList()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Later", lastSeen: Ago(100));
        _ = fake.Account("Earlier", lastSeen: Ago(200));
        MembersScreen screen = await fake.ScreenAsync();

        screen.Check = AccountCheck.Unseen30Days;
        Assert.Equal(["Earlier", "Later"], Names(screen));
        screen.Check = AccountCheck.All;

        Assert.Equal(["Admin", "Later", "Earlier"], Names(screen));
    }

    [Fact]
    public async Task RoleEnding_IsAGrantThatEndsWithinSevenDays()
    {
        long week = At(TimeSpan.FromDays(7));
        FakeMembers fake = Fake();
        _ = fake.Account("Soon", grants: [Grant("member"), Grant("teacher", At(TimeSpan.FromMilliseconds(1)))]);
        _ = fake.Account("Limit", grants: [Grant("teacher", week)]);
        _ = fake.Account("Later", grants: [Grant("teacher", week + 1)]);
        _ = fake.Account("Ended", grants: [Grant("teacher", At(TimeSpan.Zero))]);
        _ = fake.Account("Standing", grants: [Grant("teacher")]);
        _ = fake.Account("Locked", MemberStatus.Disabled, grants: [Grant("teacher", week)]);
        _ = fake.Account(string.Empty, MemberStatus.Disabled, grants: [Grant("teacher", week)]);

        Assert.Equal(["Soon", "Limit", "Locked"], await ShownAsync(fake, AccountCheck.RoleEnding));
    }

    [Fact]
    public async Task Elevated_IsARoleOfTheAdministratorTierOrAbove()
    {
        FakeMembers fake = Fake();
        OrganizationRoleDefinitionWire[] roles =
        [
            new() { Slug = "owner", Priority = 255 },
            new() { Slug = "admin", Priority = 200 },
            new() { Slug = "deputy", Priority = 199 },
        ];
        _ = fake.Client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, roles)));
        _ = fake.Account("Owner", grants: [Grant("owner")]);
        _ = fake.Account("Deputy", grants: [Grant("deputy")]);
        _ = fake.Account("Former", grants: [Grant("deputy"), Grant("admin", At(TimeSpan.Zero))]);
        _ = fake.Account("Locked", MemberStatus.Disabled, grants: [Grant("admin")]);
        _ = fake.Account(string.Empty, MemberStatus.Disabled, grants: [Grant("admin")]);

        Assert.Equal(["Admin", "Owner", "Locked"], await ShownAsync(fake, AccountCheck.Elevated));
    }

    [Fact]
    public async Task Elevated_WithoutTheRightToReadRoles_IsNotOfferedAndLeavesNoneOut()
    {
        FakeMembers fake = Fake();
        _ = fake.Denied.Add(AdminPermissions.RoleRead);
        _ = fake.Account("Binh");
        MembersScreen screen = await fake.ScreenAsync();

        screen.Check = AccountCheck.Elevated;

        Assert.False(screen.CanCheckElevated);
        Assert.Equal(AccountCheck.All, screen.AppliedCheck);
        Assert.Equal(["Admin", "Binh"], Names(screen));
    }

    [Fact]
    public async Task Elevated_ChosenBeforeTheRolesArrive_IsAppliedWhenTheyDo()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Binh");
        MembersScreen screen = new(
            () => fake.Client.Members, () => fake.Client.Roles, () => fake.Client.Compliance, static _ => true, static () => FakeMembers.Self)
        {
            Check = AccountCheck.Elevated,
        };

        await screen.LoadAsync();

        Assert.Equal(["Admin"], Names(screen));
    }

    [Fact]
    public async Task Check_CombinesWithTheTextAndTheStatus()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("An Nguyen", lastSeen: Ago(100));
        _ = fake.Account("An Tran", MemberStatus.Invited, lastSeen: Ago(100));
        _ = fake.Account("Binh", MemberStatus.Invited, lastSeen: Ago(100));
        _ = fake.Account("An Le", MemberStatus.Invited, lastSeen: Ago(1));
        MembersScreen screen = await fake.ScreenAsync();

        screen.Check = AccountCheck.Unseen30Days;
        screen.Query = "an";
        screen.StatusFilter = MemberStatus.Invited;

        Assert.Equal(["An Tran"], Names(screen));
    }

    [Fact]
    public async Task Check_ThatNobodyMatches_SaysSo()
    {
        MembersScreen screen = await Fake().ScreenAsync();

        screen.Check = AccountCheck.RoleEnding;

        Assert.Empty(screen.Visible);
        Assert.Equal("Members_NoMatch", screen.EmptyKey);
    }

    [Fact]
    public async Task Check_OnTheBasicList_IsIgnored()
    {
        FakeMembers fake = Fake();
        _ = fake.Denied.Add(AdminPermissions.MemberRead);
        FakeMemberDirectory.Serve(fake.Client.Members, [new OrganizationMemberSnapshot(Guid.CreateVersion7(), "An", "an@acme.vn")]);
        MembersScreen screen = await fake.ScreenAsync();

        screen.Check = AccountCheck.NotYetIn;

        Assert.False(screen.IsAdminList);
        Assert.Equal(AccountCheck.All, screen.AppliedCheck);
        Assert.Equal(["An"], Names(screen));
    }

    [Fact]
    public async Task Overview_FigureAndTheListBehindIt_NameTheSameAccounts()
    {
        FakeMembers fake = Fake();
        _ = fake.Account("Never", MemberStatus.Invited);
        _ = fake.Account("Temporary", lastSeen: Ago(1), mustChange: true);
        _ = fake.Account("In", lastSeen: Ago(1));
        _ = fake.Account("Locked", MemberStatus.Disabled);
        _ = fake.Account(string.Empty, MemberStatus.Disabled);
        using ChannelAccountsScreen channels = new(() => null, static _ => false, fake.Time!);
        using StaffReminderWatch reminders = new(() => null, static _ => true, static () => false, fake.Time!);
        OverviewScreen overview = new(() => null, () => fake.Client.Members, () => null, () => null, channels, reminders, static _ => true, fake.Time!);

        await overview.Members.LoadAsync();
        string[] shown = await ShownAsync(fake, AccountCheck.NotYetIn);

        Assert.Equal(["Admin", "Never", "Temporary"], shown);
        Assert.Equal(shown.Length, overview.Members.Data!.NotYetIn.Value);
    }

    [Theory]
    [InlineData("members?check=not-yet-in", AccountCheck.NotYetIn)]
    [InlineData("members?check=unseen-30", AccountCheck.Unseen30Days)]
    [InlineData("members?check=unseen-90", AccountCheck.Unseen90Days)]
    [InlineData("members?check=role-ending", AccountCheck.RoleEnding)]
    [InlineData("members?check=elevated", AccountCheck.Elevated)]
    [InlineData("members?lang=vi&check=elevated#top", AccountCheck.Elevated)]
    [InlineData("members", AccountCheck.All)]
    [InlineData("members?check=", AccountCheck.All)]
    [InlineData("members?check=Elevated", AccountCheck.All)]
    [InlineData("members?check=3", AccountCheck.All)]
    public void Address_NamesTheChoice_AndAnUnknownValueIsIgnored(string address, AccountCheck check)
        => Assert.Equal(check, AccountCheckRules.FromAddress(address));

    [Fact]
    public void Address_OfEveryChoice_ReadsBack()
    {
        foreach (AccountCheck check in Enum.GetValues<AccountCheck>())
        {
            Assert.Equal(check, AccountCheckRules.FromAddress(AccountCheckRules.Address(check)));
        }

        Assert.Equal("members", AccountCheckRules.Address(AccountCheck.All));
    }

    [Fact]
    public void ReturnAddress_KeepsALinkToAFilteredList_ForTheFirstSignIn()
    {
        ReturnAddress link = new();
        link.Remember("members?check=unseen-90");

        Assert.Equal("members?check=unseen-90", link.TakeAfterSignIn());
    }
}
