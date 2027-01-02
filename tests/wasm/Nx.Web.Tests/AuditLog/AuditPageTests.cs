// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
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
}
