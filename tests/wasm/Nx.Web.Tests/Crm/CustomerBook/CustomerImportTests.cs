// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

public sealed class CustomerImportTests
{
    private readonly ICustomerBookSocketClient _client = Substitute.For<ICustomerBookSocketClient>();
    private readonly List<IReadOnlyList<CustomerImportDraft>> _sent = [];
    private readonly HashSet<string> _permissions = [AdminPermissions.ConversationAssign];
    private Func<CancellationToken, Task> _wait = static _ => Task.CompletedTask;
    private int _waits;
    private Func<IReadOnlyList<CustomerImportDraft>, Task<CustomerImportResponse>> _answer = static packet
        => Task.FromResult(Answer(packet, static _ => CustomerImportOutcome.Added));

    public CustomerImportTests()
        => _ = _client.ImportAsync(Arg.Any<IReadOnlyList<CustomerImportDraft>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                IReadOnlyList<CustomerImportDraft> packet = call.ArgAt<IReadOnlyList<CustomerImportDraft>>(0);
                _sent.Add(packet);
                return _answer(packet);
            });

    [Fact]
    public async Task APacketRefusedForComingTooFast_IsSentAgainWithTheSameIds()
    {
        int asked = 0;
        _answer = packet => ++asked == 1
            ? Task.FromException<CustomerImportResponse>(TooFast())
            : Task.FromResult(Answer(packet, static _ => CustomerImportOutcome.Added));
        CustomerImport import = await this.PreviewAsync("name\nAn").ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal((2, 1, 1), (_sent.Count, _waits, import.AddedCount));
        Assert.Equal(_sent[0][0].Id, _sent[1][0].Id);
        Assert.Null(import.ErrorKey);
    }

    [Fact]
    public async Task ALimitThatNeverEnds_GivesTheError_AndTheLinesCanBeSentAgain()
    {
        _answer = static _ => Task.FromException<CustomerImportResponse>(TooFast());
        CustomerImport import = await this.PreviewAsync("name\nAn").ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(("Error_RateLimited", 10, 11), (import.ErrorKey, _waits, _sent.Count));
        Assert.True(import.CanRetry);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavingOrLosingTheRightDuringTheWait_SendsNoMore(bool leaves)
    {
        _answer = static _ => Task.FromException<CustomerImportResponse>(TooFast());
        TaskCompletionSource waiting = new();
        CancellationToken waited = default;
        _wait = ct =>
        {
            waited = ct;
            return waiting.Task;
        };
        CustomerImport import = await this.PreviewAsync("name\nAn").ConfigureAwait(true);
        Task run = import.ConfirmAsync();

        if (leaves)
        {
            import.Abort();
            Assert.True(waited.IsCancellationRequested);
        }
        else
        {
            _ = _permissions.Remove(AdminPermissions.ConversationAssign);
        }

        waiting.SetResult();
        await run.ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal(ImportPhase.Closed, import.Phase);
    }

    private static RequestRejectedException TooFast()
        => new(ProtocolReason.RATE_LIMITED, ProtocolAdvice.NONE, 0x40FA, 1, TimeSpan.Zero, 0);

    [Fact]
    public async Task Preview_SendsNothing()
    {
        CustomerImport import = await this.PreviewAsync("name,phone\nAn,0900000001\n,0900000002").ConfigureAwait(true);

        Assert.Equal(ImportPhase.Preview, import.Phase);
        Assert.Equal(1, import.ValidCount);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Open_NeedsTheRightToAssign()
    {
        _ = _permissions.Remove(AdminPermissions.ConversationAssign);
        CustomerImport import = this.NewImport();

        import.Open();
        await import.LoadFileAsync(static _ => Task.FromResult(Encoding.UTF8.GetBytes("name\nAn"))).ConfigureAwait(true);

        Assert.Equal(ImportPhase.Closed, import.Phase);
        Assert.Empty(import.Lines);
    }

    [Fact]
    public async Task LoadFile_RefusesAFileOverOneMegabyte_AndOneThatIsNotUtf8()
    {
        CustomerImport import = this.NewImport();
        import.Open();

        await import.LoadFileAsync(static _ => Task.FromResult(new byte[CustomerFileReader.MaxBytes + 1])).ConfigureAwait(true);
        Assert.Equal("Book_Import_TooBig", import.ErrorKey);

        await import.LoadFileAsync(static _ => Task.FromResult(new byte[] { 0xC3, 0x28 })).ConfigureAwait(true);
        Assert.Equal("Import_File_Encoding", import.ErrorKey);
    }

    [Fact]
    public async Task Confirm_SendsTheGoodLinesFiftyAPacket_EachWithItsOwnId()
    {
        CustomerImport import = await this.PreviewAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 120)) + "\n" + new string('a', 101))
            .ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal([50, 50, 20], _sent.Select(static p => p.Count));
        Assert.Equal(120, _sent.SelectMany(static p => p).Select(static d => d.Id).Where(static id => id != Guid.Empty).Distinct().Count());
        Assert.Equal((ImportPhase.Result, 120, 1), (import.Phase, import.AddedCount, import.SkippedCount));
        Assert.False(import.CanRetry);
    }

    [Fact]
    public async Task Result_SavesTheSkippedLinesWithWhy()
    {
        _answer = static packet => Task.FromResult(Answer(packet, static d => d.Customer.DisplayName switch
        {
            "Binh" => CustomerImportOutcome.NumberInUse,
            "Chi" => CustomerImportOutcome.Invalid,
            _ => CustomerImportOutcome.Added,
        }));
        CustomerImport import = await this.PreviewAsync("name,phone\nAn,0900000001\nBinh,0900000002\nChi,\n,0900000003").ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);
        IReadOnlyList<IReadOnlyList<string>> rows = import.SkippedRows(["h"], static l => l.State + "/" + l.Problem?.Key);

        Assert.Equal((1, 3), (import.AddedCount, import.SkippedCount));
        Assert.Equal(
            ["Binh|0900 000 002|NumberInUse/", "Chi||Invalid/", "|0900 000 003|Invalid/Book_Import_NoName"],
            rows.Skip(1).Select(static r => $"{r[0]}|{r[1]}|{r[5]}"));
    }

    [Fact]
    public async Task ALostConnection_LeavesTheUnansweredLines_ToBeSentAgainWithTheSameIds()
    {
        _answer = packet => _sent.Count == 2
            ? Task.FromException<CustomerImportResponse>(new TimeoutException())
            : Task.FromResult(Answer(packet, static _ => CustomerImportOutcome.Added));
        CustomerImport import = await this.PreviewAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 60))).ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal((ImportPhase.Result, 50, ScreenErrors.Network), (import.Phase, import.AddedCount, import.ErrorKey));
        Assert.True(import.CanRetry);

        await import.RetryAsync().ConfigureAwait(true);

        Assert.Equal(_sent[1].Select(static d => d.Id), _sent[2].Select(static d => d.Id));
        Assert.Equal((60, false, null), (import.AddedCount, import.CanRetry, import.ErrorKey));
    }

    [Fact]
    public async Task ARefusal_StopsTheRun()
    {
        _answer = static _ => Task.FromResult(new CustomerImportResponse(OpStatus.Forbidden, []));
        CustomerImport import = await this.PreviewAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 60))).ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal((0, "Error_Forbidden"), (import.AddedCount, import.ErrorKey));
    }

    [Fact]
    public async Task LosingTheRight_StopsTheRunAndDropsTheFile()
    {
        _answer = packet =>
        {
            _ = _permissions.Remove(AdminPermissions.ConversationAssign);
            return Task.FromResult(Answer(packet, static _ => CustomerImportOutcome.Added));
        };
        CustomerImport import = await this.PreviewAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 60))).ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal(ImportPhase.Closed, import.Phase);
        Assert.Empty(import.Lines);
    }

    [Fact]
    public async Task Abort_DuringARun_DropsTheFileAtOnce_AndSendsNoMore()
    {
        TaskCompletionSource<CustomerImportResponse> held = new();
        _answer = _ => held.Task;
        CustomerImport import = await this.PreviewAsync("name\n" + string.Join('\n', Enumerable.Repeat("An", 60))).ConfigureAwait(true);
        Task run = import.ConfirmAsync();

        import.Close();
        Assert.Equal(ImportPhase.Running, import.Phase);
        import.Abort();

        Assert.Empty(import.Lines);
        held.SetResult(Answer(_sent[0], static _ => CustomerImportOutcome.Added));
        await run.ConfigureAwait(true);
        Assert.Equal(ImportPhase.Closed, import.Phase);
        _ = Assert.Single(_sent);
    }

    [Fact]
    public async Task AFileReadAfterTheDialogClosed_IsDropped()
    {
        TaskCompletionSource<byte[]> reading = new();
        CustomerImport import = this.NewImport();
        import.Open();
        Task load = import.LoadFileAsync(_ => reading.Task);

        import.Close();
        reading.SetResult(Encoding.UTF8.GetBytes("name\nAn"));
        await load.ConfigureAwait(true);

        Assert.Equal(ImportPhase.Closed, import.Phase);
        Assert.Empty(import.Lines);
    }

    private static CustomerImportResponse Answer(
        IReadOnlyList<CustomerImportDraft> packet,
        Func<CustomerImportDraft, CustomerImportOutcome> outcome)
        => new(OpStatus.Ok, [.. packet.Select(outcome)]);

    private CustomerImport NewImport() => new(() => _client, _permissions.Contains, (_, ct) =>
        {
            _waits++;
            return _wait(ct);
        });

    private async Task<CustomerImport> PreviewAsync(string file)
    {
        CustomerImport import = this.NewImport();
        import.Open();
        await import.LoadFileAsync(_ => Task.FromResult(Encoding.UTF8.GetBytes(file))).ConfigureAwait(true);
        return import;
    }
}
