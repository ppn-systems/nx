// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Pages.Organization;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.AuditLog;

/// <summary>The audit page: its foot, and the panel of one entry. Without resources a text is its key.</summary>
public sealed class AuditPageTests
{
    [Fact]
    public async Task Foot_NamesTheWayThroughTheLogAndItsTotal_AndThePanelAsksForNothing()
    {
        ISocketSession client = FakeSocketSessionFactory.NewSession();
        _ = client.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", [AdminPermissions.AuditRead])));
        DateTimeOffset now = new(2026, 3, 11, 5, 0, 0, TimeSpan.Zero);
        AuditEntrySnapshot entry = new(
            Guid.CreateVersion7(), now.ToUnixTimeMilliseconds(), AuditAction.CustomRoleDeleted, Guid.CreateVersion7(), "Lê An",
            AuditTargetKind.None, Guid.Empty, Guid.Empty, string.Empty, "{\"slug\":\"support-lead\"}");
        _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, [entry], true, new PagedTotal(1000, true))));
        FakeSocketSessionFactory factory = new();
        factory.Enqueue(client);
        FakeTimeProvider time = new(now);
        AdminSession admin = await PortalPageHarness.SignInAsync(factory, Guid.CreateVersion7(), time).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable adminScope = admin.ConfigureAwait(true);
        RecordingJs js = new();
        ServiceCollection services = PortalPageHarness.Services(admin, time, new FixedNavigation("audit"), js);
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        using DomRenderer page = new(provider, js);

        await page.ShowAsync<Audit>().ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.HasClass("act-detail")).ConfigureAwait(true) is not null).ConfigureAwait(true);

        string text = (await page.NodesAsync().ConfigureAwait(true))[0].Text;
        Assert.Contains("Audit_Newer", text, StringComparison.Ordinal);
        Assert.Contains("Audit_Older", text, StringComparison.Ordinal);
        Assert.Contains("Pager_MoreThan", text, StringComparison.Ordinal);
        Assert.Contains("Audit_Noun_Many", text, StringComparison.Ordinal);
        int asked = client.Compliance.ReceivedCalls().Count() + client.Members.ReceivedCalls().Count();

        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-detail")).ConfigureAwait(true))!).ConfigureAwait(true);

        Assert.Contains("support-lead", (await page.ByIdAsync("audit-entry").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal(asked, client.Compliance.ReceivedCalls().Count() + client.Members.ReceivedCalls().Count());

        await page.ClickAsync(await page.ByIdAsync("audit-entry-close").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "audit-entry").ConfigureAwait(true));
    }

    // A sign-in and a setting no group fits both say their group, and each detail button is told apart by act and time.
    [Fact]
    public async Task EveryRow_SaysItsGroup_AndNamesItsDetailButtonByActAndTime()
    {
        ISocketSession client = FakeSocketSessionFactory.NewSession();
        _ = client.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", [AdminPermissions.AuditRead])));
        DateTimeOffset now = new(2026, 3, 11, 5, 0, 0, TimeSpan.Zero);
        AuditEntrySnapshot signIn = new(
            Guid.CreateVersion7(), now.ToUnixTimeMilliseconds(), AuditAction.PasswordSignInSucceeded, Guid.CreateVersion7(), "Lê An",
            AuditTargetKind.None, Guid.Empty, Guid.Empty, string.Empty, "{\"via\":\"operatorAddOwner\"}");
        AuditEntrySnapshot receipts = signIn with { Id = Guid.CreateVersion7(), Action = AuditAction.ChatReceiptsEnabled };
        _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, [signIn, receipts], false, new PagedTotal(2, false))));
        FakeSocketSessionFactory factory = new();
        factory.Enqueue(client);
        FakeTimeProvider time = new(now);
        AdminSession admin = await PortalPageHarness.SignInAsync(factory, Guid.CreateVersion7(), time).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable adminScope = admin.ConfigureAwait(true);
        RecordingJs js = new();
        ServiceCollection services = PortalPageHarness.Services(admin, time, new FixedNavigation("audit"), js, "Resources");
        ServiceProvider provider = services.BuildServiceProvider();
        await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
        using DomRenderer page = new(provider, js);
        IStringLocalizer<Strings> texts = provider.GetRequiredService<IStringLocalizer<Strings>>();

        await page.ShowAsync<Audit>().ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.HasClass("act-detail")).ConfigureAwait(true) is not null).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        string[] buttons = [.. nodes.Where(static n => n.HasClass("act-detail")).Select(static n => n.Attribute("aria-label")!)];
        string moment = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.Equal(
            [
                string.Format(CultureInfo.CurrentCulture, texts["Audit_DetailsOf"].Value, texts["Audit_Name_6"].Value, moment),
                string.Format(CultureInfo.CurrentCulture, texts["Audit_DetailsOf"].Value, texts["Audit_Name_42"].Value, moment),
            ],
            buttons);
        Assert.All(buttons, static name => Assert.DoesNotContain("Lê An", name, StringComparison.Ordinal));
        Assert.Equal(
            [texts["Audit_Mark_Security"].Value, texts["Audit_Mark_Other"].Value],
            nodes.Where(static n => n.HasClass("audit-group")).Select(static n => n.Text.Trim()));
        // A sign-in that succeeded is not painted as something to look into.
        Assert.DoesNotContain(nodes, static n => n.HasClass("badge--warning"));

        await page.ClickAsync(nodes.First(static n => n.HasClass("act-detail"))).ConfigureAwait(true);

        string panel = (await page.ByIdAsync("audit-entry").ConfigureAwait(true)).Text;
        Assert.Contains(texts["Audit_Via_operatorAddOwner"].Value, panel, StringComparison.Ordinal);
    }
}
