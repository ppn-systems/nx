// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The files tab without a page: what is sent, what is said, and what stops when.</summary>
public sealed class StaffFilesScreenTests
{
    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly HashSet<string> _nodes =
        [AdminPermissions.StaffRecordRead, AdminPermissions.StaffRecordManage, AdminPermissions.StaffRecordReveal];
    private readonly IStaffRecordSocketClient _client = Substitute.For<IStaffRecordSocketClient>();
    private readonly StaffFake _staff;
    private readonly StaffFilesFake _server;
    private readonly TransferFake _transfer = new();
    private StaffRecordScreen _record = default!;
    private StaffFilesScreen _files = default!;
    private StorageOptions _storage = new() { Origin = "https://store.example.com" };
    private bool _offline;

    public StaffFilesScreenTests()
    {
        _staff = new StaffFake(_client);
        _server = new StaffFilesFake(_client);
    }

    [Fact]
    public async Task ARunOfThreeFiles_WhoseSecondFails_SendsTheThird_AndNamesTheSecond()
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10), ("hai.pdf", "application/pdf", 10), ("ba.pdf", "application/pdf", 10));
        _transfer.Results.Enqueue(TransferResult.Done);
        _transfer.Results.Enqueue(TransferResult.Failed);

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "Bằng cấp").ConfigureAwait(true);

        Assert.Equal(["ba.pdf", "mot.pdf"], _files.Files!.Select(static f => f.Name).Order(StringComparer.Ordinal));
        StaffUpload failed = Assert.Single(_files.Uploads);
        Assert.Equal(("hai.pdf", StaffUploadState.Failed, "StaffFile_Error_Transfer", true), (failed.Label, failed.State, failed.ErrorKey, failed.CanRetry));
        Assert.False(_files.IsRunning);

        await _files.RetryAsync(failed).ConfigureAwait(true);

        Assert.Empty(_files.Uploads);
        Assert.Equal(3, _files.Files!.Count);
        _ = Assert.Single(_transfer.Taken.Distinct(), k => k == "k2");
    }

    [Fact]
    public async Task CancellingTheSecond_SendsNeitherTheRestNorACompletion()
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10), ("hai.pdf", "application/pdf", 10), ("ba.pdf", "application/pdf", 10));
        TaskCompletionSource<TransferResult> held = new();
        _transfer.Results.Enqueue(TransferResult.Done);
        Task run;
        int sends = 0;
        _files.Changed += () =>
        {
            // The second upload is held.
            if (_transfer.Sent.Count == 1 && sends == 0)
            {
                sends = 1;
                _transfer.Held = held;
            }
        };
        run = _files.ChooseAsync(StaffFileKind.Degree, "in", "x");
        Assert.Equal(2, _transfer.Sent.Count);
        _transfer.Progress!(40);
        Assert.Equal(40, _files.Uploads[0].Percent);

        _files.CancelRun();
        _ = held.TrySetResult(TransferResult.Stopped);
        await run.ConfigureAwait(true);

        Assert.Equal(2, _transfer.Sent.Count);
        _ = Assert.Single(_server.Completed);
        Assert.Empty(_files.Uploads);
        Assert.Contains(TransferGroup.Upload, _transfer.Stopped);
        Assert.Contains("k2", _transfer.Dropped);
        Assert.Contains("k3", _transfer.Dropped);
        Assert.False(_files.IsRunning);
    }

    [Fact]
    public async Task ALostCompletionAnswer_SendsTheSameCompletionOnce_AndNoSecondUpload_EvenWithAFileOfTheSameName()
    {
        await this.OpenAsync().ConfigureAwait(true);
        _ = _server.Add(_record.Record!.RecordId, StaffFileKind.Degree, "scan.pdf", "application/pdf");
        await _files.LoadAsync().ConfigureAwait(true);
        this.Choose(("scan.pdf", "application/pdf", 10));
        _server.LoseCompletions = 1;

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        Assert.Equal(2, _server.Completed.Count);
        Assert.Equal(_server.Completed[0].ObjectId, _server.Completed[1].ObjectId);
        _ = Assert.Single(_transfer.Sent);
        _ = Assert.Single(_server.Requested);
        Assert.Empty(_files.Uploads);
    }

    [Theory]
    [InlineData(OpStatus.Unavailable)]
    public async Task AnUnavailableCompletion_TriedAgain_SendsNoBytes(OpStatus status)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _server.CompleteStatus.Enqueue(status);

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);
        StaffUpload failed = Assert.Single(_files.Uploads);
        Assert.Equal("StaffFile_Error_NotFiled", failed.ErrorKey);
        await _files.RetryAsync(failed).ConfigureAwait(true);

        _ = Assert.Single(_transfer.Sent);
        _ = Assert.Single(_server.Requested);
        Assert.Equal(2, _server.Completed.Count);
        Assert.Equal(_server.Completed[0].ObjectId, _server.Completed[1].ObjectId);
        Assert.Empty(_files.Uploads);
    }

    [Theory]
    [InlineData(OpStatus.NotFound, "StaffFile_Error_Expired")]
    [InlineData(OpStatus.Invalid, "StaffFile_Error_Refused")]
    public async Task ARefusedCompletion_MeansANewUpload(OpStatus status, string key)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _server.CompleteStatus.Enqueue(status);

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);
        StaffUpload failed = Assert.Single(_files.Uploads);
        Assert.Equal(key, failed.ErrorKey);
        if (failed.CanRetry)
        {
            await _files.RetryAsync(failed).ConfigureAwait(true);
            Assert.Equal(2, _transfer.Sent.Count);
        }
    }

    [Theory]
    [InlineData(OpStatus.Unavailable, true, "StaffFile_Error_StoreAway")]
    [InlineData(OpStatus.Unavailable, false, "StaffFile_Error_NotTaking")]
    [InlineData(OpStatus.Conflict, true, "StaffFile_Error_StorageFull")]
    [InlineData(OpStatus.Invalid, true, "StaffFile_Error_Refused")]
    [InlineData(OpStatus.Forbidden, true, "Error_Forbidden")]
    public async Task ARefusedRequest_IsToldApartByTheListReadAfterIt(OpStatus status, bool encrypts, string key)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _server.RequestStatus = status;
        _server.StoreEncrypts = encrypts;

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        Assert.Equal(key == "Error_Forbidden" ? ScreenErrors.ForStatus(status) : key, Assert.Single(_files.Uploads).ErrorKey);
        Assert.Empty(_transfer.Sent);
    }

    [Fact]
    public async Task AnInvalidAnswerAtAHundredFiles_DoesNotBlameTheType()
    {
        await this.OpenAsync().ConfigureAwait(true);
        for (int i = 0; i < 99; i++)
        {
            _ = _server.Add(_record.Record!.RecordId, StaffFileKind.Other, "a" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        await _files.LoadAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _server.RequestStatus = OpStatus.Invalid;
        _ = _server.Add(_record.Record!.RecordId, StaffFileKind.Other, "another");

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        Assert.Equal("StaffFile_Error_Count", Assert.Single(_files.Uploads).ErrorKey);
    }

    [Theory]
    [InlineData("cv.docx", "", Docx)]
    [InlineData("cv.PDF", "", "application/pdf")]
    [InlineData("photo.jpeg", "application/octet-stream", "image/jpeg")]
    [InlineData("photo.png", "image/png", "image/png")]
    public async Task ATypeTheBrowserDoesNotName_IsTakenFromTheExtension(string name, string browser, string sent)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose((name, browser, 10));

        await _files.ChooseAsync(StaffFileKind.Cv, "in", "x").ConfigureAwait(true);

        Assert.Equal(sent, Assert.Single(_server.Requested).Type);
    }

    [Theory]
    [InlineData("anh.heic", "image/heic", 10, "StaffFile_Error_Type")]
    [InlineData("anh.heic", "", 10, "StaffFile_Error_Type")]
    [InlineData("rong.pdf", "application/pdf", 0, "StaffFile_Error_Empty")]
    [InlineData("to.pdf", "application/pdf", StaffFileLimits.MaxBytes + 1, "StaffFile_Error_TooLarge")]
    public async Task WhatCannotBeTaken_SendsNothing(string name, string type, long size, string key)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose((name, type, size));

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        Assert.Equal(key, Assert.Single(_files.Uploads).ErrorKey);
        Assert.False(Assert.Single(_files.Uploads).CanRetry);
        Assert.Empty(_server.Requested);
        Assert.Contains("k1", _transfer.Dropped);
    }

    [Fact]
    public async Task TheHundredAndFirstFile_SendsNothing()
    {
        await this.OpenAsync().ConfigureAwait(true);
        for (int i = 0; i < 99; i++)
        {
            _ = _server.Add(_record.Record!.RecordId, StaffFileKind.Other, "a" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        await _files.LoadAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10), ("hai.pdf", "application/pdf", 10));

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        _ = Assert.Single(_server.Requested);
        Assert.Equal("StaffFile_Error_Count", Assert.Single(_files.Uploads).ErrorKey);
    }

    [Fact]
    public async Task ALongNameAndAControlCharacter_AreStoredAtTheFirstTry()
    {
        await this.OpenAsync().ConfigureAwait(true);
        // The 196th character is the first half of a pair, which the cut must not split.
        string longName = new string('a', 195) + "\U0001F600.docx";
        this.Choose((longName, Docx, 10), ("hợp\u0007 đồng\n.pdf", "application/pdf", 10), ("\u0001 ", "application/pdf", 10));

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "Bằng cấp").ConfigureAwait(true);

        string[] sent = [.. _server.Completed.Select(static c => c.Edit.Name)];
        Assert.Equal(new string('a', 195) + ".docx", sent[0]);
        Assert.Equal("hợp đồng.pdf", sent[1]);
        Assert.Equal("Bằng cấp", sent[2]);
        Assert.All(sent, static n => Assert.True(n.Length <= StaffFileLimits.MaxName && !n.Any(char.IsControl)));
        Assert.Empty(_files.Uploads);
    }

    [Fact]
    public async Task AnIdPicture_IsSentWithoutAName()
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("Nguyen Van Thu 079.jpg", "image/jpeg", 10));

        await _files.ChooseAsync(StaffFileKind.IdCardFront, "in", "CCCD").ConfigureAwait(true);

        Assert.Equal(string.Empty, Assert.Single(_server.Completed).Edit.Name);
    }

    [Fact]
    public async Task AnAccountWithoutARecord_AsksForNoFiles_AndTheFirstUploadMakesOneRecord_AlsoAfterAFailure()
    {
        Guid account = this.AddAccount();
        await this.OpenAccountAsync(account).ConfigureAwait(true);
        Assert.Equal(0, _server.Listed);
        Assert.Empty(_files.Files!);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _server.RequestStatus = OpStatus.Unavailable;
        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);
        _ = Assert.Single(_staff.Records);
        _server.RequestStatus = OpStatus.Ok;

        await _files.RetryAsync(Assert.Single(_files.Uploads)).ConfigureAwait(true);

        _ = Assert.Single(_staff.Records);
        _ = _client.ReceivedWithAnyArgs(1).EnsureRecordAsync(default, default, default);
        _ = Assert.Single(_files.Files!);
    }

    [Fact]
    public async Task ThreeFilesForAnAccountWithoutARecord_TheSecondFailing_MakeOneRecord()
    {
        Guid account = this.AddAccount();
        await this.OpenAccountAsync(account).ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10), ("hai.pdf", "application/pdf", 10), ("ba.pdf", "application/pdf", 10));
        _transfer.Results.Enqueue(TransferResult.Done);
        _transfer.Results.Enqueue(TransferResult.Failed);

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        _ = Assert.Single(_staff.Records);
        Assert.Equal(2, _files.Files!.Count);
        Assert.True(_files.IsHolding);
        await _files.RetryAsync(Assert.Single(_files.Uploads)).ConfigureAwait(true);
        Assert.False(_files.IsHolding);
        Assert.Equal(3, _files.Files!.Count);
        _ = _client.ReceivedWithAnyArgs(1).EnsureRecordAsync(default, default, default);
    }

    [Fact]
    public async Task AReconnectBetweenChoosingAndSending_KeepsTheFile_AndSendsItOnce()
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        _offline = true;

        Task run = _files.ChooseAsync(StaffFileKind.Degree, "in", "x");
        Assert.True(_files.IsRunning);
        Assert.Empty(_server.Requested);
        Assert.Equal(StaffUploadState.Waiting, Assert.Single(_files.Uploads).State);
        await _files.LoadAsync().ConfigureAwait(true);
        _offline = false;
        _files.ConnectionChanged();
        await run.ConfigureAwait(true);

        _ = Assert.Single(_server.Requested);
        _ = Assert.Single(_transfer.Sent);
        Assert.Empty(_files.Uploads);
    }

    [Fact]
    public async Task ALinkRequestThatTimesOut_IsAskedOnceMore()
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        int calls = 0;
        _ = _client.RequestFileUploadAsync(default, default!, default, default).ReturnsForAnyArgs(call =>
            ++calls == 1 ? throw new TimeoutException() : Task.FromResult(new StaffFileUpload(OpStatus.Unavailable, Guid.Empty, string.Empty, string.Empty, new Dictionary<string, string>())));

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);

        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(StaffFileKind.Contract, true)]
    [InlineData(StaffFileKind.Degree, false)]
    public async Task AContractOrDecision_ReadsTheRecordAgain(StaffFileKind kind, bool reads)
    {
        await this.OpenAsync().ConfigureAwait(true);
        _client.ClearReceivedCalls();
        this.Choose(("mot.pdf", "application/pdf", 10));

        await _files.ChooseAsync(kind, "in", "x").ConfigureAwait(true);

        _ = _client.Received(reads ? 1 : 0).GetAsync(_record.Record!.RecordId, Arg.Any<System.Threading.CancellationToken>());
    }

    [Fact]
    public async Task Replacing_WithAFailedUpload_DeletesNothing()
    {
        StaffFile old = await this.OpenWithFileAsync(StaffFileKind.Cv).ConfigureAwait(true);
        this.Choose(("moi.pdf", "application/pdf", 10));
        _transfer.Results.Enqueue(TransferResult.Failed);

        await _files.ChooseAsync(StaffFileKind.Cv, "in", "x", old.FileId).ConfigureAwait(true);

        Assert.Empty(_server.Deleted);
    }

    [Fact]
    public async Task Replacing_DeletesTheOldOneOnlyWhenTheNewOneIsStored()
    {
        StaffFile old = await this.OpenWithFileAsync(StaffFileKind.Cv).ConfigureAwait(true);
        this.Choose(("moi.pdf", "application/pdf", 10));

        await _files.ChooseAsync(StaffFileKind.Cv, "in", "x", old.FileId).ConfigureAwait(true);

        Assert.Equal([old.FileId], _server.Deleted);
        Assert.Equal("moi.pdf", Assert.Single(_files.Files!).Name);
    }

    [Fact]
    public async Task Replacing_WithARefusedDeletion_KeepsBoth_SaysWhy_AndOffersOnlyToDeleteAgain()
    {
        StaffFile old = await this.OpenWithFileAsync(StaffFileKind.Cv).ConfigureAwait(true);
        this.Choose(("moi.pdf", "application/pdf", 10));
        _server.DeleteStatus = OpStatus.Conflict;

        await _files.ChooseAsync(StaffFileKind.Cv, "in", "x", old.FileId).ConfigureAwait(true);

        Assert.Equal(2, _files.Files!.Count);
        Assert.Equal("StaffFile_Replace_Hold", _files.LeftOld[old.FileId]);
        _server.DeleteStatus = OpStatus.Ok;
        await _files.DeleteLeftOldAsync(old.FileId).ConfigureAwait(true);
        Assert.Empty(_files.LeftOld);
        _ = Assert.Single(_files.Files!);
        _ = Assert.Single(_transfer.Sent);
    }

    [Fact]
    public async Task Replacing_WithALostAnswerToTheDeletion_ReadsTheList_AndSaysTheConnection()
    {
        StaffFile old = await this.OpenWithFileAsync(StaffFileKind.Cv).ConfigureAwait(true);
        this.Choose(("moi.pdf", "application/pdf", 10));
        _ = _client.DeleteFileAsync(default, default).ThrowsAsyncForAnyArgs(new TimeoutException());

        await _files.ChooseAsync(StaffFileKind.Cv, "in", "x", old.FileId).ConfigureAwait(true);

        Assert.Equal("StaffFile_Replace_Connection", _files.LeftOld[old.FileId]);
        Assert.Equal(2, _files.Files!.Count);
    }

    [Fact]
    public async Task Correcting_SavesNameKindAndRow()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);
        Guid row = this.GiveContract();
        await _record.LoadAsync(_record.Record!.RecordId).ConfigureAwait(true);

        _files.OpenEdit(file);
        _files.Edit!.Name = " mới\u0001.pdf ";
        _files.Edit.SetKind(StaffFileKind.Contract);
        _files.Edit.ContractRowId = row;
        await _files.SaveEditAsync().ConfigureAwait(true);

        StaffFileEdit sent = Assert.Single(_server.Changed);
        Assert.Equal(new StaffFileEdit(StaffFileKind.Contract, "mới.pdf", row, Guid.Empty), sent);
        Assert.Null(_files.Edit);
        Assert.Equal(StaffFileKind.Contract, Assert.Single(_files.Files!).Kind);
    }

    [Fact]
    public async Task Correcting_ANewKind_ClearsTheRowThatNoLongerFits()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Contract).ConfigureAwait(true);
        _files.OpenEdit(file);
        _files.Edit!.ContractRowId = Guid.CreateVersion7();

        _files.Edit.SetKind(StaffFileKind.Decision);
        Assert.Equal(Guid.Empty, _files.Edit.ContractRowId);
        _files.Edit.EventRowId = Guid.CreateVersion7();
        _files.Edit.SetKind(StaffFileKind.Degree);

        Assert.Equal(Guid.Empty, _files.Edit.EventRowId);
    }

    [Fact]
    public async Task Correcting_IntoAnIdKindDropsTheName_AndOutOfItAsksForOne()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);
        _files.OpenEdit(file);
        _files.Edit!.SetKind(StaffFileKind.IdCardFront);
        await _files.SaveEditAsync().ConfigureAwait(true);
        Assert.Equal(string.Empty, Assert.Single(_server.Changed).Name);

        _files.OpenEdit(Assert.Single(_files.Files!));
        Assert.True(_files.Edit!.WasIdCard);
        _files.Edit.SetKind(StaffFileKind.Degree);
        await _files.SaveEditAsync().ConfigureAwait(true);
        Assert.Equal("StaffFile_Error_Name", _files.ActionErrorKey);
        _ = Assert.Single(_server.Changed);
    }

    [Fact]
    public async Task Correcting_AStaleFile_ThatAlreadyIsWhatWasTyped_IsSaved_ElseShowsThePresentOne()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);
        _files.OpenEdit(file);
        _files.Edit!.Name = "cua-toi.pdf";
        _server.Files[0] = _server.Files[0] with { Name = "cua-toi.pdf", Version = 2 };
        await _files.SaveEditAsync().ConfigureAwait(true);
        Assert.Null(_files.Edit);

        _files.OpenEdit(_server.Files[0]);
        _files.Edit!.Name = "them.pdf";
        _server.Files[0] = _server.Files[0] with { Name = "cua-nguoi-khac.pdf", Version = 3 };
        await _files.SaveEditAsync().ConfigureAwait(true);

        Assert.Equal("StaffFile_Error_Stale", _files.ActionErrorKey);
        Assert.Equal(("them.pdf", "cua-nguoi-khac.pdf"), (_files.Edit!.Name, _files.Edit.Present!.Name));
        await _files.SaveEditAsync().ConfigureAwait(true);
        Assert.Null(_files.Edit);
        Assert.Equal("them.pdf", _server.Files[0].Name);
    }

    [Fact]
    public async Task Correcting_ToARowThatIsGone_SaysSo_AndReadsTheRecordAgain()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Contract).ConfigureAwait(true);
        _files.OpenEdit(file);
        _files.Edit!.ContractRowId = Guid.CreateVersion7();
        _server.ChangeStatus = OpStatus.Invalid;
        _client.ClearReceivedCalls();

        await _files.SaveEditAsync().ConfigureAwait(true);

        Assert.Equal("StaffFile_Error_RowGone", _files.ActionErrorKey);
        Assert.Equal(Guid.Empty, _files.Edit!.ContractRowId);
        _ = _client.Received(1).GetAsync(_record.Record!.RecordId, Arg.Any<System.Threading.CancellationToken>());
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "StaffFile_Error_DeleteHold")]
    [InlineData(OpStatus.Ok, null)]
    [InlineData(OpStatus.NotFound, null)]
    public async Task Deleting_SaysAHold_AndAGoneFileCountsAsDeleted(OpStatus status, string? key)
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);
        _server.DeleteStatus = status;
        _files.AskDelete(file);

        await _files.DeleteAsync().ConfigureAwait(true);

        Assert.Equal(key, _files.ActionErrorKey);
        Assert.Equal(key is null, _files.Deletion is null);
    }

    [Fact]
    public async Task OnePressSendsOneRequest_AndNothingIsFetchedByReading()
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree, "image/png").ConfigureAwait(true);
        await _files.LoadAsync().ConfigureAwait(true);
        Assert.Equal((0, 0), (_server.Opened, _server.Downloaded));

        await _files.OpenAsync(file).ConfigureAwait(true);
        await _files.OpenAsync(file).ConfigureAwait(true);
        Assert.Equal((1, 0), (_server.Opened, _server.Downloaded));

        // Downloading what is open in the preview is a request of its own.
        await _files.DownloadAsync(file, "x").ConfigureAwait(true);
        Assert.Equal((1, 1), (_server.Opened, _server.Downloaded));
    }

    [Theory]
    [InlineData(TransferResult.ForeignOrigin, "StaffFile_Error_OtherServer")]
    [InlineData(TransferResult.Failed, "StaffFile_Error_Read")]
    public async Task AFileThatCannotBeFetched_SaysWhy(TransferResult result, string key)
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree, "image/png").ConfigureAwait(true);
        _transfer.Results.Enqueue(result);
        await _files.OpenAsync(file).ConfigureAwait(true);
        Assert.Equal(key, _files.PreviewErrorKey);
        _files.ClosePreview();
        _transfer.Results.Enqueue(result);
        await _files.DownloadAsync(file, "x").ConfigureAwait(true);
        Assert.Equal(key, _files.DownloadErrorKey);
    }

    [Theory]
    [InlineData(AdminPermissions.StaffRecordReveal)]
    [InlineData(AdminPermissions.StaffRecordRead)]
    [InlineData("leave")]
    [InlineData("forget")]
    public async Task LosingWhatAllowsIt_ClosesAnOpenPreview_AndALateAnswerBringsNothingBack(string lost)
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree, "image/png").ConfigureAwait(true);
        TaskCompletionSource<TransferResult> held = new();
        _transfer.Held = held;
        Task open = _files.OpenAsync(file);
        Assert.True(_files.IsPreviewLoading);

        await this.LoseAsync(lost).ConfigureAwait(true);
        _ = held.TrySetResult(TransferResult.Done);
        await open.ConfigureAwait(true);

        Assert.Null(_files.Preview);
        Assert.Contains(TransferGroup.Show, _transfer.Stopped);
        Assert.Contains(StaffFilesScreen.PreviewImage, _transfer.Cleared);
    }

    [Theory]
    [InlineData(AdminPermissions.StaffRecordReveal)]
    [InlineData(AdminPermissions.StaffRecordRead)]
    [InlineData("leave")]
    [InlineData("forget")]
    public async Task LosingWhatAllowsIt_StopsARunningDownload_AndReleasesWhatWasSaved(string lost)
    {
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);
        TaskCompletionSource<TransferResult> held = new();
        _transfer.Held = held;
        Task download = _files.DownloadAsync(file, "x");

        await this.LoseAsync(lost).ConfigureAwait(true);
        _ = held.TrySetResult(TransferResult.Failed);
        await download.ConfigureAwait(true);

        Assert.Contains(TransferGroup.Save, _transfer.Stopped);
        Assert.True(_transfer.Released > 0);
        Assert.Null(_files.DownloadErrorKey);
        Assert.False(_files.IsDownloading(file.FileId));
    }

    [Theory]
    [InlineData(AdminPermissions.StaffRecordManage)]
    [InlineData(AdminPermissions.StaffRecordRead)]
    [InlineData("leave")]
    [InlineData("forget")]
    public async Task LosingWhatAllowsIt_StopsARunningUpload_AndALateAnswerSendsNoCompletion(string lost)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        TaskCompletionSource<TransferResult> held = new();
        _transfer.Held = held;
        Task run = _files.ChooseAsync(StaffFileKind.Degree, "in", "x");
        Assert.True(_files.IsRunning);

        await this.LoseAsync(lost).ConfigureAwait(true);
        _ = held.TrySetResult(TransferResult.Done);
        await run.ConfigureAwait(true);

        Assert.False(_files.IsRunning);
        Assert.Empty(_files.Uploads);
        Assert.Empty(_server.Completed);
        Assert.Contains(TransferGroup.Upload, _transfer.Stopped);
        Assert.Contains("k1", _transfer.Dropped);
    }

    [Fact]
    public async Task LosingReveal_KeepsTheList_AndLosingBothDropsEveryName_AndGainingOneReadsAgain()
    {
        _ = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);

        await this.LoseAsync(AdminPermissions.StaffRecordReveal).ConfigureAwait(true);
        Assert.Equal("a.pdf", Assert.Single(_files.Files!).Name);
        await this.LoseAsync(AdminPermissions.StaffRecordManage).ConfigureAwait(true);
        StaffFile unnamed = Assert.Single(_files.Files!);
        Assert.Equal((string.Empty, string.Empty), (unnamed.Name, unnamed.UploaderName));

        int listed = _server.Listed;
        _ = _nodes.Add(AdminPermissions.StaffRecordReveal);
        await _files.FollowRightsAsync().ConfigureAwait(true);
        Assert.Equal(listed + 1, _server.Listed);
        Assert.Equal("a.pdf", Assert.Single(_files.Files!).Name);
    }

    [Fact]
    public async Task ReadAlone_HoldsNoName_FromTheFirstList()
    {
        _ = _nodes.Remove(AdminPermissions.StaffRecordManage);
        _ = _nodes.Remove(AdminPermissions.StaffRecordReveal);

        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree).ConfigureAwait(true);

        Assert.Equal((string.Empty, string.Empty), (file.Name, file.UploaderName));
    }

    [Fact]
    public async Task WithoutReveal_APressAsksForNoLink()
    {
        _ = _nodes.Remove(AdminPermissions.StaffRecordReveal);
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree, "image/png").ConfigureAwait(true);

        await _files.OpenAsync(file).ConfigureAwait(true);
        await _files.DownloadAsync(file, "x").ConfigureAwait(true);

        Assert.Equal((0, 0), (_server.Opened, _server.Downloaded));
        Assert.Null(_files.Preview);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnceTheStoreTakesNoFile_ATryAgainAsksForNoUpload_ButStillFilesWhatWasSent(bool sent)
    {
        await this.OpenAsync().ConfigureAwait(true);
        this.Choose(("mot.pdf", "application/pdf", 10));
        if (sent)
        {
            _server.CompleteStatus.Enqueue(OpStatus.Unavailable);
        }
        else
        {
            _transfer.Results.Enqueue(TransferResult.Failed);
        }

        await _files.ChooseAsync(StaffFileKind.Degree, "in", "x").ConfigureAwait(true);
        _server.StoreEncrypts = false;
        await _files.LoadAsync().ConfigureAwait(true);
        StaffUpload failed = Assert.Single(_files.Uploads);

        Assert.Equal(sent, _files.MayRetry(failed));
        await _files.RetryAsync(failed).ConfigureAwait(true);

        _ = Assert.Single(_server.Requested);
        _ = Assert.Single(_transfer.Sent);
        Assert.Equal(sent ? 2 : 0, _server.Completed.Count);
    }

    [Fact]
    public async Task WithoutTheAddress_NothingMoves()
    {
        _storage = new StorageOptions();
        StaffFile file = await this.OpenWithFileAsync(StaffFileKind.Degree, "image/png").ConfigureAwait(true);

        await _files.OpenAsync(file).ConfigureAwait(true);
        await _files.DownloadAsync(file, "x").ConfigureAwait(true);

        Assert.Equal((0, 0), (_server.Opened, _server.Downloaded));
        Assert.False(_files.CanUpload);
        Assert.False(_files.IsAddressUnknown);
        _storage = new StorageOptions { Unknown = true };
        await this.OpenAsync().ConfigureAwait(true);
        Assert.True(_files.IsAddressUnknown);
    }

    [Theory]
    [InlineData(StaffPaperKind.IdCard, "Contract IdCardFront IdCardBack Degree Cv HealthCertificate")]
    [InlineData(StaffPaperKind.NotGiven, "Contract IdCardFront IdCardBack Degree Cv HealthCertificate")]
    [InlineData(StaffPaperKind.Passport, "Contract IdCardFront Degree Cv HealthCertificate")]
    public void WhatIsMissing_LeavesOutDecisionsOthersAndTheBackOfAPassport(StaffPaperKind paper, string expected)
    {
        Assert.Equal(expected, string.Join(' ', StaffFileRules.Missing([], paper)));
        Assert.Empty(StaffFileRules.Missing(StaffFileRules.Slots, paper));
    }

    [Fact]
    public void EveryKindButNone_HasASlot()
        => Assert.Equal(Enum.GetValues<StaffFileKind>().Where(static k => k != StaffFileKind.NotGiven), StaffFileRules.Slots.Order());

    [Fact]
    public void EveryTextKeyOfTheFiles_IsInBothLanguages()
    {
        string root = PortalAssets.RepositoryPath(Path.Combine("wasm", "Nx.Web.ViewModels", "Screens"));
        string source = string.Join('\n', Directory.GetFiles(root, "StaffFile*.cs").Select(File.ReadAllText));
        string[] keys = [.. source.Split('"').Where(static p => p.StartsWith("StaffFile_", StringComparison.Ordinal)).Distinct()];

        Assert.True(keys.Length > 15);
        foreach (string file in new[] { "Resources/Strings.resx", "Resources/Strings.en.resx" })
        {
            string texts = PortalAssets.ReadSource(file);
            Assert.All(keys, k => Assert.Contains($"name=\"{k}\"", texts, StringComparison.Ordinal));
        }
    }

    private async Task LoseAsync(string lost)
    {
        if (lost == "leave")
        {
            _files.Leave();
        }
        else if (lost == "forget")
        {
            _files.Forget();
        }
        else
        {
            _ = _nodes.Remove(lost);
            await _files.FollowRightsAsync().ConfigureAwait(true);
        }
    }

    private void Choose(params (string Name, string Type, long Size)[] files)
    {
        _transfer.Chosen.Clear();
        _transfer.Chosen.AddRange(files);
    }

    private Guid AddAccount()
    {
        Guid id = Guid.CreateVersion7();
        _staff.Accounts.Add(new AdminMemberSnapshot(id, "Người Thử", "thu@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
        return id;
    }

    private Guid GiveContract()
    {
        Guid row = Guid.CreateVersion7();
        _staff.Change(_record.Record!.RecordId, r => r with { Contracts = [new StaffContract(row, Guid.Empty, StaffContractType.FixedTerm, "HĐ-01", 20260101, 0)] });
        return row;
    }

    private void Screens()
    {
        _record = new StaffRecordScreen(() => _client, _nodes.Contains, static () => false, _time);
        _files = new StaffFilesScreen(_record, () => _client, _nodes.Contains, _transfer, _storage, () => _offline);
        _record.Files = _files;
    }

    private async Task OpenAsync()
    {
        this.Screens();
        await _record.LoadAsync(_staff.Add("Người Thử").RecordId).ConfigureAwait(true);
        await _files.LoadAsync().ConfigureAwait(true);
    }

    private async Task OpenAccountAsync(Guid account)
    {
        this.Screens();
        await _record.LoadAccountAsync(account).ConfigureAwait(true);
        await _files.LoadAsync().ConfigureAwait(true);
    }

    private async Task<StaffFile> OpenWithFileAsync(StaffFileKind kind, string type = "application/pdf")
    {
        await this.OpenAsync().ConfigureAwait(true);
        _ = _server.Add(_record.Record!.RecordId, kind, "a.pdf", type);
        await _files.LoadAsync().ConfigureAwait(true);
        return Assert.Single(_files.Files!);
    }
}
