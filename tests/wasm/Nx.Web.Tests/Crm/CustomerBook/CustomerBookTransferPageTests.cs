// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.AspNetCore.Components.Forms;
using NSubstitute;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>Adding customers from a file and saving them as one, on the table of all customers.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomerBookTransferPageTests : CustomerBookHarness
{
    private static readonly string[] s_assigner = [.. Reader, AdminPermissions.ConversationAssign];
    private static readonly string[] s_exporter = [.. Lead, AdminPermissions.ExportMember];

    private readonly List<IReadOnlyList<CustomerImportDraft>> _sent = [];
    private readonly List<CustomerBookFilter> _exported = [];

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheButtons_FollowTheRights(bool assigns, bool exports)
    {
        DomRenderer page = await this.ShowBookAsync(exports ? s_exporter : assigns ? s_assigner : Reader).ConfigureAwait(true);

        Assert.Equal(assigns, await page.FindAsync(static n => n.Attribute("id") == "book-import").ConfigureAwait(true) is not null);
        Assert.Equal(exports, await page.FindAsync(static n => n.Attribute("id") == "book-export").ConfigureAwait(true) is not null);
    }

    [Fact]
    public async Task AFile_IsPreviewed_ThenSentOnlyWhenAgreed_AndTheTableReadAgain()
    {
        DomRenderer page = await this.ShowImportAsync("name,phone\nAn,0900000001\n,0900000002").ConfigureAwait(true);

        Assert.Empty(_sent);
        Assert.Equal("customers.csv", (await page.ByIdAsync("book-import-filename").ConfigureAwait(true)).Text.Trim());
        string problems = (await page.ByIdAsync("book-import-problems").ConfigureAwait(true)).Text;
        Assert.Contains("Book_Import_NoName", problems, StringComparison.Ordinal);
        Assert.Contains("0900000002", problems, StringComparison.Ordinal);
        Assert.DoesNotContain("0900000001", problems, StringComparison.Ordinal);
        int reads = this.Asked.Count;

        await ClickAsync(page, "book-import-confirm").ConfigureAwait(true);

        Assert.Equal("An", Assert.Single(Assert.Single(_sent)).Customer.DisplayName);
        _ = await page.ByIdAsync("book-import-result").ConfigureAwait(true);
        Assert.Equal(reads + 1, this.Asked.Count);

        await ClickAsync(page, "book-import-skipped").ConfigureAwait(true);

        (string identifier, string arguments) = this.Js.Calls[^1];
        Assert.Equal("nxFile.save", identifier);
        Assert.StartsWith("customers-skipped.csv|\uFEFF", arguments, StringComparison.Ordinal);
        Assert.Contains("\"0900 000 002\"", arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("0900 000 001", arguments, StringComparison.Ordinal);

        await ClickAsync(page, "book-import-close").ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-import-result").ConfigureAwait(true));
    }

    [Fact]
    public async Task ALostAnswer_CanBeSentAgainFromTheResult()
    {
        DomRenderer page = await this.ShowImportAsync("name\nAn").ConfigureAwait(true);
        _ = this.Book.ImportAsync(Arg.Any<IReadOnlyList<CustomerImportDraft>>(), Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<CustomerImportResponse>(new TimeoutException()),
            _ => Task.FromResult(new CustomerImportResponse(OpStatus.Ok, [CustomerImportOutcome.Added])));
        await ClickAsync(page, "book-import-confirm").ConfigureAwait(true);
        _ = await page.ByIdAsync("book-import-error").ConfigureAwait(true);

        await ClickAsync(page, "book-import-retry").ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "book-import-retry" or "book-import-error").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public async Task TheSampleFile_IsReadWithNoProblem_InEitherLanguage(string resources)
    {
        DomRenderer page = await this.ShowBookAsync(s_assigner).ConfigureAwait(true);
        await ClickAsync(page, "book-import").ConfigureAwait(true);
        await ClickAsync(page, "book-import-sample").ConfigureAwait(true);
        Dictionary<string, string> texts = XDocument.Parse(PortalAssets.ReadSource(resources)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);

        // The test's localizer answers with the key: put the language's words in its place.
        string file = this.Js.Calls[^1].Arguments.Split('|', 2)[1].TrimStart('\uFEFF');
        foreach (string key in texts.Keys.OrderByDescending(static k => k.Length))
        {
            file = file.Replace("\"" + key + "\"", "\"" + texts[key] + "\"", StringComparison.Ordinal);
        }

        Assert.Null(CustomerFileReader.Read(file, out IReadOnlyList<CustomerFileLine> lines));
        CustomerFileLine line = Assert.Single(lines);
        Assert.Null(line.Problem);
        Assert.All(line.Cells, static cell => Assert.NotEmpty(cell));
    }

    [Fact]
    public async Task Saving_AsksFirst_ThenReadsTheFiltersSet_AndSavesTheFullNumbers()
    {
        DomRenderer page = await this.ShowBookAsync(s_exporter, "customers?view=all&phone=yes&bought=yes&order=name&dir=asc", this.ArrangeExport)
            .ConfigureAwait(true);

        await ClickAsync(page, "book-export").ConfigureAwait(true);

        Assert.Contains("Book_Export_Warning", (await page.ByIdAsync("book-export-warning").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Empty(_exported);

        await ClickAsync(page, "book-export-confirm").ConfigureAwait(true);

        CustomerBookFilter filter = Assert.Single(_exported);
        Assert.Equal(this.LastAsked with { Limit = 0, Page = 0 }, filter);
        Assert.Equal((InboxPhoneFilter.WithPhone, CustomerBookOrder.Name, true), (filter.Phone, filter.Order, filter.Ascending));
        (string identifier, string arguments) = this.Js.Calls[^1];
        Assert.Equal("nxFile.save", identifier);
        Assert.StartsWith("customers.csv|\uFEFF\"Book_Name\"", arguments, StringComparison.Ordinal);
        Assert.Contains("\"Khách Lan\",\"0900 000 001\",\"Channels_Kind_Zalo\",\"Mới\",\"Khách quen\",\"Đồng Nghiệp\",\"2\"", arguments, StringComparison.Ordinal);
        Assert.Contains("Toast_CustomersSaved", this.Toasts);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-export-confirm").ConfigureAwait(true));
    }

    [Fact]
    public async Task Saying_No_SavesNothing()
    {
        DomRenderer page = await this.ShowBookAsync(s_exporter, arrange: this.ArrangeExport).ConfigureAwait(true);
        await ClickAsync(page, "book-export").ConfigureAwait(true);

        await ClickAsync(page, "book-export-cancel").ConfigureAwait(true);

        Assert.Empty(_exported);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-export-confirm").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationAssign)]
    [InlineData(AdminPermissions.ConversationRead)]
    public async Task LosingARight_ClosesTheFileDialog_AndDropsTheFile(string lost)
    {
        DomRenderer page = await this.ShowImportAsync("name\nAn").ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushPermissions!([.. s_exporter.Where(p => p != lost)])).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "book-import-summary" or "book-import-confirm").ConfigureAwait(true));
        await PushAsync(page, () => this.Data.PushPermissions!(s_exporter)).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-import-summary").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(AdminPermissions.ExportMember)]
    [InlineData(AdminPermissions.ConversationRead)]
    public async Task LosingARight_ClosesTheSavingDialog(string lost)
    {
        DomRenderer page = await this.ShowBookAsync(s_exporter, arrange: this.ArrangeExport).ConfigureAwait(true);
        await ClickAsync(page, "book-export").ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushPermissions!([.. s_exporter.Where(p => p != lost)])).ConfigureAwait(true);
        await PushAsync(page, () => this.Data.PushPermissions!(s_exporter)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-export-confirm").ConfigureAwait(true));
    }

    [Fact]
    public async Task LeavingTheTable_StopsARunningImport()
    {
        TaskCompletionSource<CustomerImportResponse> held = new();
        DomRenderer page = await this.ShowImportAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 60))).ConfigureAwait(true);
        _ = this.Book.ImportAsync(Arg.Any<IReadOnlyList<CustomerImportDraft>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _sent.Add(call.ArgAt<IReadOnlyList<CustomerImportDraft>>(0));
            return held.Task;
        });
        Task run = ClickAsync(page, "book-import-confirm");

        await PushAsync(page, () => this.Navigation.Go("customers")).ConfigureAwait(true);
        held.SetResult(new CustomerImportResponse(OpStatus.Ok, [.. Enumerable.Repeat(CustomerImportOutcome.Added, 50)]));
        await run.ConfigureAwait(true);

        _ = Assert.Single(_sent);
    }

    [Fact]
    public async Task ARefusedImportPacket_IsSentAgainByThePageAfterTheWait()
    {
        DomRenderer page = await this.ShowImportAsync("name\nAn").ConfigureAwait(true);
        _ = this.Book.ImportAsync(Arg.Any<IReadOnlyList<CustomerImportDraft>>(), Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<CustomerImportResponse>(TooFast()),
            _ => Task.FromResult(new CustomerImportResponse(OpStatus.Ok, [CustomerImportOutcome.Added])));

        Task run = ClickAsync(page, "book-import-confirm");

        Assert.False(run.IsCompleted);
        await PushAsync(page, () => this.Time.Advance(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
        await run.ConfigureAwait(true);
        _ = await page.ByIdAsync("book-import-result").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-import-error").ConfigureAwait(true));
    }

    [Fact]
    public async Task ARefusedExportPage_IsAskedAgainByThePage_AndNoCountIsShownBeforeThereIsOne()
    {
        DomRenderer page = await this.ShowBookAsync(s_exporter, arrange: this.ArrangeExport).ConfigureAwait(true);
        _ = this.Book.ExportAsync(Arg.Any<Guid>(), Arg.Any<CustomerBookFilter>(), Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<CustomerExportPage>(TooFast()),
            _ => Task.FromResult(new CustomerExportPage(OpStatus.Ok, Guid.CreateVersion7(), [], false, 0, false)));
        await ClickAsync(page, "book-export").ConfigureAwait(true);

        Task run = ClickAsync(page, "book-export-confirm");

        Assert.Equal("Book_Export_Starting", (await page.ByIdAsync("book-export-running").ConfigureAwait(true)).Text.Trim());
        Assert.False(run.IsCompleted);
        await PushAsync(page, () => this.Time.Advance(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
        await run.ConfigureAwait(true);
        Assert.Contains("Toast_CustomersSaved", this.Toasts);
    }

    private static RequestRejectedException TooFast()
        => new(ProtocolReason.RATE_LIMITED, ProtocolAdvice.NONE, 0x40FA, 1, TimeSpan.Zero, 0);

    private void ArrangeExport()
        => _ = this.Book.ExportAsync(default, default!, default).ReturnsForAnyArgs(call =>
        {
            _exported.Add(call.ArgAt<CustomerBookFilter>(1));

            // As the server does: an empty id starts an export. There is one page here.
            return Task.FromResult(call.ArgAt<Guid>(0) != Guid.Empty
                ? new CustomerExportPage(OpStatus.NotFound, Guid.Empty, [], false, 0, false)
                : new CustomerExportPage(
                OpStatus.Ok,
                Guid.CreateVersion7(),
                [
                    new CustomerExportEntry(
                        this.Lan.ContactId, this.Lan.DisplayName, "0900000001", this.Lan.ChannelKinds, this.Lan.StageId, this.Lan.TagIds,
                        this.Lan.AssigneeMemberIds, 2, 0, 0, 0),
                ],
                false,
                1,
                false));
        });

    private async Task<DomRenderer> ShowImportAsync(string file)
    {
        DomRenderer page = await this.ShowBookAsync(s_exporter).ConfigureAwait(true);
        _ = this.Book.ImportAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            IReadOnlyList<CustomerImportDraft> packet = call.ArgAt<IReadOnlyList<CustomerImportDraft>>(0);
            _sent.Add(packet);
            return Task.FromResult(new CustomerImportResponse(OpStatus.Ok, [.. packet.Select(static _ => CustomerImportOutcome.Added)]));
        });
        await ClickAsync(page, "book-import").ConfigureAwait(true);
        InputFile input = (await page.ComponentAsync<InputFile>().ConfigureAwait(true))!;
        await page.Dispatcher.InvokeAsync(() => input.OnChange.InvokeAsync(new InputFileChangeEventArgs([new ChosenFile(file)])))
            .ConfigureAwait(true);
        return page;
    }

    private sealed class ChosenFile(string text) : IBrowserFile
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(text);

        public string Name => "customers.csv";

        public DateTimeOffset LastModified => default;

        public long Size => _bytes.Length;

        public string ContentType => "text/csv";

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
            => new MemoryStream(_bytes);
    }
}
