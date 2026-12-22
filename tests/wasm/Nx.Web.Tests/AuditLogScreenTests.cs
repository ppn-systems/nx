// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests;

public sealed class AuditLogScreenTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone("utc+7", TimeSpan.FromHours(7), "utc+7", "utc+7");

    private static AuditEntrySnapshot Entry(AuditAction action = AuditAction.MemberDisabled, string detail = "")
        => new(Guid.CreateVersion7(), 1_700_000_000_000, action, Guid.CreateVersion7(), "Owner", AuditTargetKind.Member, Guid.CreateVersion7(), Guid.CreateVersion7(), "An", detail);

    private static (AuditLogScreen Screen, ISocketSession Client) Create(IReadOnlyList<AuditEntrySnapshot> entries, bool hasMore, Func<string, bool>? can = null)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<OrganizationMemberSnapshot> members = [];
        _ = client.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        _ = client.Compliance.ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, entries, hasMore)));
        // 2026-03-10 20:30 UTC is 2026-03-11 03:30 in UTC+7.
        FakeTimeProvider time = new(new DateTimeOffset(2026, 3, 10, 20, 30, 0, TimeSpan.Zero));
        return (new AuditLogScreen(() => client.Compliance, () => client.Members, can ?? (static _ => true), time, s_zone), client);
    }

    [Fact]
    public void KnownActions_IncludeSignInFailedAndLockedOut()
    {
        Assert.Contains(AuditAction.PasswordSignInFailed, AuditText.KnownActions);
        Assert.Contains(AuditAction.SignInLockedOut, AuditText.KnownActions);
        Assert.True(AuditText.IsKnown(AuditAction.PasswordSignInFailed));
        Assert.True(AuditText.IsKnown(AuditAction.SignInLockedOut));
    }

    [Fact]
    public void KnownActions_IncludeDataSubjectActions()
    {
        AuditAction[] actions =
        [
            AuditAction.DataSubjectExportRequested,
            AuditAction.DataSubjectExportGenerated,
            AuditAction.DataSubjectExportDownloaded,
            AuditAction.MemberErased,
            AuditAction.ContactErased,
            AuditAction.DataSubjectRequestBlocked,
            AuditAction.DataSubjectErasureRequested,
            AuditAction.GroupSenderErased,
        ];
        foreach (AuditAction action in actions)
        {
            Assert.Contains(action, AuditText.KnownActions);
            Assert.True(AuditText.IsKnown(action));
        }
    }

    [Fact]
    public void Dropdown_NewActions_HaveNameAndSentenceKeysInBothResx()
    {
        foreach (string file in new[] { "Resources/Strings.resx", "Resources/Strings.en.resx" })
        {
            HashSet<string> keys = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
                .Select(static d => d.Attribute("name")!.Value)
                .ToHashSet(StringComparer.Ordinal);
            foreach (AuditAction action in new[] { AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut })
            {
                Assert.Contains(AuditText.NameKey(action), keys);
                Assert.Contains(AuditText.SentenceKey(action), keys);
            }
        }

        // The automatic lockout must not reuse the administrator disable/enable labels (13 and 14).
        Assert.NotEqual(AuditText.NameKey(AuditAction.MemberDisabled), AuditText.NameKey(AuditAction.SignInLockedOut));
    }

    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public void FriendActions_AreFilterable_WithNameSentenceAndRefusalTexts(string file)
    {
        Dictionary<string, string> texts = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);
        foreach (AuditAction action in new[]
        {
            AuditAction.FriendLookupStarted,
            AuditAction.FriendRequestStarted,
            AuditAction.FriendRequestWithdrawn,
            AuditAction.FriendAttemptRefused,
        })
        {
            Assert.Contains(action, AuditText.KnownActions);
            Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
            Assert.NotEmpty(texts[AuditText.NameKey(action)]);
            Assert.NotEmpty(texts[AuditText.SentenceKey(action)]);
        }

        AuditDetailItem refusal = Assert.Single(AuditDetail.Parse("{\"channelAccountId\":\"0b8f3f0e-1111-2222-3333-444455556666\",\"refusal\":5}"));
        Assert.True(refusal.IsKnown);
        Assert.NotEmpty(texts["Audit_Detail_" + refusal.Key]);
        foreach (string code in new[] { "4", "5", "6" })
        {
            Assert.NotEmpty(texts[AuditText.RefusalKey(code)!]);
        }

        Assert.Null(AuditText.RefusalKey("99"));
    }

    [Fact]
    public async Task DefaultFilter_IsLastSevenDays()
    {
        (AuditLogScreen screen, ISocketSession client) = Create([], false);

        Assert.Equal(new DateOnly(2026, 3, 5), screen.FromDate);
        Assert.Equal(new DateOnly(2026, 3, 11), screen.ToDate);

        await screen.LoadAsync();

        DateTimeOffset from = new(2026, 3, 5, 0, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset to = new(2026, 3, 12, 0, 0, 0, TimeSpan.FromHours(7));
        _ = await client.Compliance.Received(1).ListAuditLogAsync(
            Arg.Is<AuditLogFilter>(f => f.FromUnixMs == from.ToUnixTimeMilliseconds()
                && f.ToUnixMs == to.ToUnixTimeMilliseconds()
                && f.Limit == 50
                && f.BeforeId == Guid.Empty),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadMore_SendsLastIdAsBeforeId()
    {
        AuditEntrySnapshot first = Entry();
        AuditEntrySnapshot last = Entry();
        (AuditLogScreen screen, ISocketSession client) = Create([first, last], true);
        await screen.LoadAsync();

        await screen.LoadMoreAsync();

        _ = await client.Compliance.Received(1).ListAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.BeforeId == last.Id), Arg.Any<CancellationToken>());
        Assert.Equal(4, screen.Rows.Count);
    }

    [Fact]
    public async Task HasMoreFalse_HidesLoadMore()
    {
        (AuditLogScreen screen, ISocketSession client) = Create([Entry()], false);
        await screen.LoadAsync();

        await screen.LoadMoreAsync();

        Assert.False(screen.HasMore);
        _ = await client.Compliance.Received(1).ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownAction_ShowsNumberedFallback()
    {
        (AuditLogScreen screen, _) = Create([Entry((AuditAction)200)], false);

        await screen.LoadAsync();

        AuditRow row = Assert.Single(screen.Rows);
        Assert.Equal("Audit_Sentence_Unknown", row.SentenceKey);
        Assert.Equal(200, row.ActionNumber);
        Assert.Equal("Audit_Sentence_13", AuditText.SentenceKey(AuditAction.MemberDisabled));
    }

    [Fact]
    public void Detail_UnknownKey_IsShownAsEscapedText()
    {
        AuditDetailItem[] items = AuditDetail.Parse("{\"slug\":\"support-lead\",\"permissions\":[\"a.b\",\"c.d\"],\"x\":\"<img src=x onerror=alert(1)>\"}");

        Assert.Equal(3, items.Length);
        Assert.True(items[0].IsKnown);
        Assert.Equal(["support-lead"], items[0].Values);
        Assert.Equal(["a.b", "c.d"], items[1].Values);
        AuditDetailItem unknown = items[2];
        Assert.False(unknown.IsKnown);
        Assert.Equal("x", unknown.Key);
        Assert.Equal("<img src=x onerror=alert(1)>", Assert.Single(unknown.Values));

        AuditDetailItem notJson = Assert.Single(AuditDetail.Parse("<b>not json</b>"));
        Assert.False(notJson.IsKnown);
        Assert.Equal("<b>not json</b>", Assert.Single(notJson.Values));
        Assert.Empty(AuditDetail.Parse(""));
    }

    [Fact]
    public void WithoutAuditRead_NavigationItemHidden()
    {
        Assert.DoesNotContain(NavItem.For(static node => node != AdminPermissions.AuditRead), static i => i.Href == "audit");
        Assert.Contains(NavItem.For(static _ => true), static i => i.Href == "audit" && i.LabelKey == "Nav_Audit");

        (AuditLogScreen screen, _) = Create([], false, static node => node != AdminPermissions.AuditRead);
        Assert.False(screen.CanView);
    }

    [Fact]
    public async Task LoadMore_UsesAppliedFilterNotEditedFields()
    {
        Guid actor = Guid.CreateVersion7();
        (AuditLogScreen screen, ISocketSession client) = Create([Entry()], true);
        screen.ActorMemberId = actor;
        await screen.LoadAsync();

        screen.ActorMemberId = Guid.CreateVersion7();
        screen.Action = AuditAction.PasswordChanged;
        screen.SetFrom("2026-01-01");
        await screen.LoadMoreAsync();

        _ = await client.Compliance.Received(1).ListAuditLogAsync(
            Arg.Is<AuditLogFilter>(f => f.ActorMemberId == actor && f.Action == AuditAction.None && f.BeforeId != Guid.Empty
                && f.FromUnixMs == new DateTimeOffset(2026, 3, 5, 0, 0, 0, TimeSpan.FromHours(7)).ToUnixTimeMilliseconds()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyAsync_FromAfterTo_ShowsInvalidAndSendsNothing()
    {
        (AuditLogScreen screen, ISocketSession client) = Create([], false);
        screen.SetFrom("2026-03-11");
        screen.SetTo("2026-03-01");

        await screen.ApplyAsync();

        Assert.Equal("Error_Invalid", screen.ErrorKey);
        _ = await client.Compliance.DidNotReceive().ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AuditDetail_ChannelAccountIdKey_IsNotRendered()
    {
        AuditDetailItem[] items = AuditDetail.Parse("{\"channelAccountId\":\"0b8f3f0e-1111-2222-3333-444455556666\",\"slug\":\"x\"}");

        AuditDetailItem only = Assert.Single(items);
        Assert.Equal("slug", only.Key);
        Assert.Empty(AuditDetail.Parse("{\"channelAccountId\":\"0b8f3f0e-1111-2222-3333-444455556666\"}"));
    }

    [Fact]
    public async Task ApplyAsync_ExtremeDate_ShowsInvalidAndSendsNothing()
    {
        (AuditLogScreen screen, ISocketSession client) = Create([], false);
        screen.ToDate = DateOnly.MaxValue;
        await screen.ApplyAsync();
        Assert.Equal("Error_Invalid", screen.ErrorKey);

        screen.ToDate = new DateOnly(2026, 3, 11);
        screen.FromDate = DateOnly.MinValue;
        await screen.ApplyAsync();
        Assert.Equal("Error_Invalid", screen.ErrorKey);
        _ = await client.Compliance.DidNotReceive().ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>());
    }
}
