// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Layout;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>What is due, as the portal tells it: the number, the notice, the page and the figures of the shell.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class StaffReminderPortalTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Manage = AdminPermissions.StaffRecordManage;

    private static readonly Guid s_lan = Guid.CreateVersion7();

    private FakeStaffRecords _staff = default!;

    [Theory]
    [InlineData(new[] { Read }, false, null)]
    [InlineData(new[] { Read, Manage }, false, "1")]
    [InlineData(new[] { Read, Manage }, true, "1")]
    public async Task TheMenuAndTheButtonCountWhatIsOver_ForWhoCanAct(string[] nodes, bool admin, string? number)
    {
        this.SignsInAsAdmin = admin;
        DomRenderer page = await this.OpenAsync<MainLayout>(nodes, "members", staff =>
        {
            staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261201);
            staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Paper, 20261231);
            staff.Remind(Guid.CreateVersion7(), "Minh", StaffReminderKind.Contract, 20261231, hiddenUntil: 20270105);
        }).ConfigureAwait(true);

        List<DomNode> badges = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("nav__badge"))];

        Assert.Equal(number is null, badges.Count == 0);
        Assert.All(badges, b => Assert.Equal(number, b.Text.Trim()));
        Assert.Equal(number is not null, await page.FindAsync(static n => n.Attribute("id") == "reminder-notice").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ATermThatIsOver_IsNoticedOnlyByWhoDecides(bool admin, bool noticed)
    {
        this.SignsInAsAdmin = admin;
        DomRenderer page = await this.OpenAsync<MainLayout>(
            [Read, Manage], "members", static staff => staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Retention, 20261201)).ConfigureAwait(true);

        Assert.Equal(noticed, await page.FindAsync(static n => n.Attribute("id") == "reminder-notice").ConfigureAwait(true) is not null);
    }

    [Fact]
    public async Task WhatIsOnlyAhead_HasNoNotice()
    {
        DomRenderer page = await this.OpenAsync<MainLayout>(
            [Read, Manage], "members", static staff => staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261231)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "reminder-notice").ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutTheRight_ThePageLeadsAway_AndNothingIsAsked()
    {
        _ = await this.OpenAsync<MainLayout>([AdminPermissions.AuditRead], "staff-reminders").ConfigureAwait(true);

        Assert.DoesNotContain("staff-reminders", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Empty(this.Session.StaffRecords.ReceivedCalls());
    }

    [Fact]
    public async Task ThePage_GroupsByTheOrganizationsDay_NotByTheBrowsersClock()
    {
        DomRenderer page = await this.OpenAsync<StaffReminders>([Read], "staff-reminders", static staff =>
        {
            staff.Remind(Guid.CreateVersion7(), "Later", StaffReminderKind.Contract, 20270301);
            staff.Remind(Guid.CreateVersion7(), "Month", StaffReminderKind.Contract, 20270110);
            staff.Remind(Guid.CreateVersion7(), "Week", StaffReminderKind.Contract, 20261226);
            staff.Remind(Guid.CreateVersion7(), "Over", StaffReminderKind.Paper, 20261220);
        }).ConfigureAwait(true);

        List<string> lines =
        [
            .. (await page.ByIdAsync("reminders-table").ConfigureAwait(true)).All()
                .Where(static n => n.Attribute("data-age") is not null || n.HasClass("act-open"))
                .Select(static n => n.Attribute("data-age") ?? n.Text.Trim()),
        ];

        // The server says it is 2026-12-23; by the browser's clock all four would be far ahead.
        Assert.Equal(["Over", "Over", "Week", "Week", "Month", "Month", "Later", "Later"], lines);
    }

    [Fact]
    public async Task ThePage_CountsDaysFromTheServersDate_AndLeadsToTheTabThatSettlesTheItem()
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("vi-VN");
        (CultureInfo format, CultureInfo words) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            this.Translated = true;
            DomRenderer page = await this.OpenAsync<StaffReminders>([Read], "staff-reminders", static staff =>
            {
                staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261226, probation: true);
                staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Paper, 20261220);
            }).ConfigureAwait(true);

            string text = (await page.ByIdAsync("reminders-table").ConfigureAwait(true)).Text;
            List<string?> links = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("act-open")).Select(static n => n.Attribute("href"))];

            // The server's date is 2026-12-23; the clock of the browser here is months behind it.
            Assert.Contains("còn 3 ngày", text, StringComparison.Ordinal);
            Assert.Contains("đã qua 3 ngày", text, StringComparison.Ordinal);
            Assert.Contains("thử việc", text, StringComparison.Ordinal);
            Assert.Equal([StaffRoutes.Record(s_lan), StaffRoutes.Record(s_lan, StaffRoutes.ContractsTab)], links);
        }
        finally
        {
            CultureInfo.CurrentCulture = format;
            CultureInfo.CurrentUICulture = words;
        }
    }

    [Theory]
    [InlineData("vi-VN", "Đã hết thời hạn lưu thông tin nhân viên từ ngày {0}")]
    [InlineData("en-US", "has been over since {0}")]
    public async Task ARowOfATermThatIsOver_NamesTheFirstDayOfDeleting(string name, string sentence)
    {
        // The due date is already the first day on which the record may be deleted, so no "after" it.
        CultureInfo culture = CultureInfo.GetCultureInfo(name);
        (CultureInfo format, CultureInfo words) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            this.Translated = true;
            DomRenderer page = await this.OpenAsync<StaffReminders>(
                [Read], "staff-reminders", static staff => staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Retention, 20261201)).ConfigureAwait(true);

            string text = (await page.ByIdAsync("reminders-table").ConfigureAwait(true)).Text;

            Assert.Contains(string.Format(culture, sentence, new DateOnly(2026, 12, 1).ToString("d", culture)), text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = format;
            CultureInfo.CurrentUICulture = words;
        }
    }

    [Theory]
    [InlineData("members", true)]
    [InlineData("staff-reminders", true)]
    [InlineData("overview", false)]
    public async Task TheNotice_IsInTheListOnEveryPageButTheOverview(string path, bool noticed)
    {
        DomRenderer page = await this.OpenAsync<MainLayout>(
            [Read, Manage], path, static staff => staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261201)).ConfigureAwait(true);

        Assert.Equal(noticed, await page.FindAsync(static n => n.Attribute("id") == "reminder-notice").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData(StaffReminderSilence.None, null)]
    [InlineData(StaffReminderSilence.NoTerm, "reminders-no-term")]
    [InlineData(StaffReminderSilence.LegalHold, "reminders-legal-hold")]
    public async Task ThePage_SaysWhereTheReminderIs_AndWhyTermsAreSilent(StaffReminderSilence silence, string? shown)
    {
        DomRenderer page = await this.OpenAsync<StaffReminders>([Read], "staff-reminders", staff => staff.Silence = silence).ConfigureAwait(true);

        _ = await page.ByIdAsync("reminders-only-here").ConfigureAwait(true);
        foreach (string id in new[] { "reminders-no-term", "reminders-legal-hold" })
        {
            Assert.Equal(id == shown, await page.FindAsync(n => n.Attribute("id") == id).ConfigureAwait(true) is not null);
        }
    }

    [Theory]
    [InlineData(new[] { Read }, false, false, true)]
    [InlineData(new[] { Read, Manage }, false, false, true)]
    [InlineData(new[] { Read, Manage }, true, true, false)]
    public async Task ARowOfATermThatIsOver_SaysWhoDecides(string[] nodes, bool admin, bool hides, bool needsAdmin)
    {
        this.SignsInAsAdmin = admin;
        DomRenderer page = await this.OpenAsync<StaffReminders>(nodes, "staff-reminders", staff =>
        {
            staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Retention, 20261201);

            // The server names a day of return only to who may hide the item.
            if (!hides)
            {
                staff.Due[0] = staff.Due[0] with { ReturnsOn = 0 };
            }
        }).ConfigureAwait(true);

        string text = (await page.ByIdAsync("reminders-table").ConfigureAwait(true)).Text;

        Assert.Contains("Reminders_Retention_Note", text, StringComparison.Ordinal);
        Assert.Equal(needsAdmin, text.Contains("Reminders_Retention_NeedsAdmin", StringComparison.Ordinal));
        Assert.Equal(hides, await page.FindAsync(static n => n.HasClass("act-hide")).ConfigureAwait(true) is not null);
    }

    [Fact]
    public async Task Hiding_TakesTheItemAway_AndTheFiguresFollow()
    {
        DomRenderer page = await this.OpenAsync<StaffReminders>(
            [Read, Manage], "staff-reminders", static staff => staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261201)).ConfigureAwait(true);
        StaffReminderWatch watch = (StaffReminderWatch)this.Provider.GetService(typeof(StaffReminderWatch))!;
        Assert.Equal(1, watch.Due(StaffReminderKind.Contract));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "reminders-hidden-count").ConfigureAwait(true));
        this.Session.StaffRecords.ClearReceivedCalls();

        DomNode hide = (await page.NodesAsync().ConfigureAwait(true)).Single(static n => n.HasClass("act-hide"));
        await page.RaiseAsync(hide, "onclick", new MouseEventArgs()).ConfigureAwait(true);

        Assert.Equal(0, watch.Due(StaffReminderKind.Contract));
        Assert.Equal(1, watch.Hidden);
        _ = await page.ByIdAsync("reminders-hidden-count").ConfigureAwait(true);
        _ = await page.ByIdAsync("reminders-hidden").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("act-open")).ConfigureAwait(true));
        _ = this.Session.StaffRecords.Received(1).CountRemindersAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheFigures_AreReadEveryHour_AndDroppedWithoutAConnection()
    {
        using Fixture fixture = new(Read);
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        _ = fixture.Client.Received(1).CountRemindersAsync(Arg.Any<CancellationToken>());

        fixture.Time.Advance(TimeSpan.FromMinutes(59));
        _ = fixture.Client.Received(1).CountRemindersAsync(Arg.Any<CancellationToken>());
        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        _ = fixture.Client.Received(2).CountRemindersAsync(Arg.Any<CancellationToken>());
        Assert.Equal(1, fixture.Watch.Due(StaffReminderKind.Retention));

        fixture.Connected = false;
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        fixture.Time.Advance(TimeSpan.FromHours(3));

        Assert.Null(fixture.Watch.Summary);
        Assert.Equal((0, 0), (fixture.Watch.Due(StaffReminderKind.Retention), fixture.Watch.Over));
        _ = fixture.Client.Received(2).CountRemindersAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ALateAnswer_BringsNothingBack_AndAFailedReadKeepsNoFigure()
    {
        using Fixture fixture = new(Read);
        TaskCompletionSource<(OpStatus, StaffReminderSummary?)> late = new();
        _ = fixture.Client.CountRemindersAsync(default).ReturnsForAnyArgs(late.Task);
        Task reading = fixture.Watch.SyncAsync();

        fixture.Connected = false;
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        late.SetResult((OpStatus.Ok, Summary()));
        await reading.ConfigureAwait(true);
        Assert.Null(fixture.Watch.Summary);

        fixture.Connected = true;
        _ = fixture.Client.CountRemindersAsync(default).ReturnsForAnyArgs(Task.FromResult((OpStatus.Unavailable, (StaffReminderSummary?)null)));
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        Assert.Null(fixture.Watch.Summary);
    }

    [Fact]
    public async Task AChangeOfRank_ReadsAgain_AndChangesWhatIsOverForTheMember()
    {
        using Fixture fixture = new(Read, Manage);
        await fixture.Watch.SyncAsync().ConfigureAwait(true);
        Assert.Equal(0, fixture.Watch.Over);

        fixture.IsAdmin = true;
        await fixture.Watch.SyncAsync().ConfigureAwait(true);

        Assert.Equal(1, fixture.Watch.Over);
        _ = fixture.Client.Received(2).CountRemindersAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ATemporaryPassword_AsksNothing_AndTheNumberComesOnceItIsChanged()
    {
        await this.SignInAsync([Read], "members").ConfigureAwait(true);
        FakeSocketSessionFactory factory = new();
        Microsoft.Extensions.Time.Testing.FakeTimeProvider time = new();
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        FakeStaffRecords staff = new(session.StaffRecords);
        staff.Remind(s_lan, "Lan Nguyen", StaffReminderKind.Contract, 20261201);
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_signin", Guid.CreateVersion7(), Me, Guid.CreateVersion7(), "Owner", [Read], true, string.Empty)));
        _ = session.DeviceSessions.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PasswordWriteSnapshot(OpStatus.Ok)));
        factory.Enqueue(session);
        ViewModels.Configuration.ServerOptions options = new()
        {
            WebSocketUrl = "wss://nx.example.com/ws/",
            PublicKeyHex = new string('a', 64),
            OrganizationSlug = "acme",
        };
        AdminSession admin = new(
            options, "admin.example.com", factory, new InMemoryVault(), new RecordingLock(), time, InMemoryServerKeyStore.ConfiguredTrust(options));
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable closing = admin.ConfigureAwait(true);
        using StaffReminderWatch watch = StaffReminderWatch.For(admin, time);
        await admin.StartAsync().ConfigureAwait(true);
        _ = await admin.SignInAsync("acme", "owner@example.com", "temporary-password", remember: false).ConfigureAwait(true);
        Assert.Equal(AdminState.MustChangePassword, admin.State);

        await watch.SyncAsync().ConfigureAwait(true);
        await watch.EnsureFreshAsync().ConfigureAwait(true);
        Assert.Empty(session.StaffRecords.ReceivedCalls());

        _ = await admin.ChangePasswordAsync("temporary-password", "another-password").ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        await watch.SyncAsync().ConfigureAwait(true);

        Assert.Equal(1, watch.Due(StaffReminderKind.Contract));
    }

    [Fact]
    public async Task EveryWriteThatCanChangeWhatIsDue_SaysSoOnce()
    {
        await this.SignInAsync([Read, Manage], "members").ConfigureAwait(true);
        FakeStaffRecords staff = new(this.Session.StaffRecords);
        Guid id = staff.Add("Lan Nguyen").RecordId;
        int written = 0;
        StaffRecordScreen screen = new(() => this.Session.StaffRecords, static _ => true, static () => true, this.Time, () => written++);
        await screen.LoadAsync(id).ConfigureAwait(true);

        screen.EditContract();
        StaffContractForm contract = (StaffContractForm)screen.Row!;
        contract.Type = StaffContractType.Indefinite;
        contract.SigningDate = 20260101;
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Equal(1, written);

        screen.AskDeleteRow(StaffRowKind.Contract, screen.Record!.Contracts[0].RowId);
        await screen.DeleteRowAsync().ConfigureAwait(true);
        Assert.Equal(2, written);

        screen.EditPapers();
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal(3, written);

        screen.EditLeaving();
        screen.Leaving!.Draft = new StaffLeaving(20260301, string.Empty);
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal(4, written);

        screen.EditPersonal();
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal(4, written);

        StaffRetention retention = new(() => this.Session.StaffRecords, static _ => true, static () => true, () => written++);
        await retention.LoadAsync().ConfigureAwait(true);
        retention.Open();
        retention.Draft = "24";
        await retention.SaveAsync().ConfigureAwait(true);
        Assert.Equal(5, written);

        await screen.LoadRetentionAsync().ConfigureAwait(true);
        screen.AskDelete();
        Assert.True(await screen.DeleteAsync().ConfigureAwait(true));
        Assert.Equal(6, written);
    }

    [Fact]
    public void TheNewAction_HasItsNameSentenceAndValues()
    {
        Assert.Equal("Audit_Sentence_95", AuditText.SentenceKey(AuditAction.StaffReminderChanged));
        Assert.Equal("Audit_Reminder_contract", AuditText.ValueKey(AuditAction.StaffReminderChanged, "reminder", "contract"));
        Assert.Equal("Audit_Reminder_hidden", AuditText.ValueKey(AuditAction.StaffReminderChanged, "change", "hidden"));
        Assert.All(AuditDetailReader.Parse("""{"reminder":"paper","change":"hidden","hiddenUntil":20270101}"""), static item => Assert.True(item.IsKnown));
    }

    private static StaffReminderSummary Summary()
        => new(StaffReminderSilence.None, [new StaffReminderTally(StaffReminderKind.Retention, 1, 1, 0)]);

    private async Task<DomRenderer> OpenAsync<TPage>(string[] nodes, string address, Action<FakeStaffRecords>? arrange = null)
        where TPage : Microsoft.AspNetCore.Components.IComponent
    {
        await this.SignInAsync(nodes, address).ConfigureAwait(true);
        this._staff = new FakeStaffRecords(this.Session.StaffRecords);
        arrange?.Invoke(this._staff);
        return await this.RenderAsync<TPage>().ConfigureAwait(true);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly HashSet<string> _nodes;

        public Fixture(params string[] nodes)
        {
            this._nodes = [.. nodes];
            _ = this.Client.CountRemindersAsync(default).ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, (StaffReminderSummary?)Summary())));
            this.Watch = new StaffReminderWatch(() => this.Connected ? this.Client : null, this._nodes.Contains, () => this.IsAdmin, this.Time);
        }

        public IStaffRecordSocketClient Client { get; } = Substitute.For<IStaffRecordSocketClient>();

        public FakeTimeProvider Time { get; } = new();

        public StaffReminderWatch Watch { get; }

        public bool Connected { get; set; } = true;

        public bool IsAdmin { get; set; }

        public void Dispose() => this.Watch.Dispose();
    }
}
