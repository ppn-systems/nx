// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People.Bulk;

public sealed class AccountImportTests
{
    private const string File = "name,email,roles\nAn,an@acme.vn,teacher\nBad,bad,\nBinh,binh@acme.vn,\nTaken,admin@acme.vn,";

    private readonly MembersFake _fake = new();
    private readonly List<(string Email, string Password, bool MustChange, string[] Roles)> _sent = [];
    private Func<string, OpStatus> _answer = static _ => OpStatus.Ok;

    public AccountImportTests()
        => _ = _fake.Client.Members
            .ProvisionMemberAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _sent.Add((call.ArgAt<string>(0), call.ArgAt<string>(2), call.ArgAt<bool>(3), [.. call.ArgAt<RoleGrantWire[]>(4).Select(static g => g.Slug)]));
                return Task.FromResult((_answer(call.ArgAt<string>(0)), Guid.CreateVersion7(), 0));
            });

    [Fact]
    public async Task Preview_CreatesNothing()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        Assert.Equal(ImportPhase.Preview, import.Phase);
        Assert.Equal(2, import.ValidCount);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Confirm_CreatesTheValidLines_EachWithItsOwnPasswordToChange()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(["an@acme.vn", "binh@acme.vn"], _sent.Select(static s => s.Email));
        Assert.NotEqual(_sent[0].Password, _sent[1].Password);
        Assert.All(_sent, static s => Assert.True(s.MustChange));
        Assert.Equal(["teacher"], _sent[0].Roles);
        Assert.Empty(_sent[1].Roles);
        Assert.Equal(_sent.Select(static s => s.Password), import.Items.Select(import.PasswordOf));
        Assert.True(import.HasUnsaved);
    }

    [Fact]
    public async Task Confirm_RefusedAccount_HasNoPassword_AndTheRestIsCreated()
    {
        _answer = static email => email.StartsWith("an@", StringComparison.Ordinal) ? OpStatus.Conflict : OpStatus.Ok;
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal((BulkState.Refused, "Import_Problem_Exists"), (import.Items[0].State, import.Items[0].ReasonKey));
        Assert.Null(import.PasswordOf(import.Items[0]));
        Assert.Equal(_sent[1].Password, import.PasswordOf(import.Items[1]));
    }

    [Fact]
    public async Task Confirm_LostAnswer_KeepsThePasswordThatMayBeInUse()
    {
        _answer = static _ => throw new TimeoutException();
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.All(import.Items, static i => Assert.Equal(BulkState.Unsure, i.State));
        Assert.Equal(_sent[0].Password, import.PasswordOf(import.Items[0]));
    }

    [Fact]
    public async Task Confirm_OrganizationAsksForLongerPasswords_MakesOneThatLong()
    {
        _ = _fake.Client.Members
            .ProvisionMemberAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<RoleGrantWire[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                bool longEnough = call.ArgAt<string>(2).Length >= 40;
                return Task.FromResult((longEnough ? OpStatus.Ok : OpStatus.Invalid, Guid.CreateVersion7(), longEnough ? 0 : 40));
            });
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.All(import.Items, i => Assert.Equal(40, import.PasswordOf(i)?.Length));
        Assert.All(import.Items, static i => Assert.Equal(BulkState.Done, i.State));
    }

    [Fact]
    public async Task Confirm_WithoutTheRight_SendsNothing()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);
        _ = _fake.Denied.Add(AdminPermissions.MemberCreate);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.Empty(_sent);
        Assert.Equal("Bulk_Stopped_Right", import.Runner.StoppedKey);
        Assert.False(import.HasUnsaved);
    }

    [Fact]
    public async Task Close_UnsavedPasswords_AsksFirst_ThenDropsEverything()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);
        await import.ConfirmAsync().ConfigureAwait(true);
        BulkItem first = import.Items[0];

        import.Close();
        Assert.True(import.IsConfirmingDiscard);
        import.KeepResult();
        Assert.Equal((ImportPhase.Result, false), (import.Phase, import.IsConfirmingDiscard));
        import.Close();
        import.Close();

        Assert.Equal(ImportPhase.Closed, import.Phase);
        Assert.Empty(import.Items);
        Assert.Null(import.PasswordOf(first));
    }

    [Fact]
    public async Task Close_SavedResult_ClosesAtOnce()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);
        await import.ConfirmAsync().ConfigureAwait(true);
        IReadOnlyList<IReadOnlyList<string>> rows = import.ResultRows(["n", "e", "p", "o"], static i => i.State.ToString());
        Assert.Equal(["An", "an@acme.vn", _sent[0].Password, "Done"], rows[1]);

        import.MarkSaved();
        Assert.False(import.HasUnsaved);
        import.Close();

        Assert.Equal(ImportPhase.Closed, import.Phase);
    }

    [Fact]
    public async Task Abort_PageLeftWithAResult_DropsThePasswords()
    {
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);
        await import.ConfirmAsync().ConfigureAwait(true);

        import.Abort();

        Assert.False(import.HasUnsaved);
        Assert.Equal(ImportPhase.Closed, import.Phase);
    }

    [Theory]
    [InlineData(new byte[] { 0xEA, 0x61 }, "Import_File_Encoding")]
    [InlineData(new byte[] { 0x61 }, "Import_File_Header")]
    public async Task LoadFile_Unreadable_SaysWhy(byte[] bytes, string key)
    {
        MembersScreen screen = await _fake.ScreenAsync().ConfigureAwait(true);
        screen.Import.Open();

        await screen.Import.LoadFileAsync(bytes).ConfigureAwait(true);

        Assert.Equal((ImportPhase.Choose, key), (screen.Import.Phase, screen.Import.ErrorKey));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadFile_ClosedWhileReading_StaysClosed(bool readFails)
    {
        MembersScreen screen = await _fake.ScreenAsync().ConfigureAwait(true);
        screen.Import.Open();
        TaskCompletionSource<byte[]> slow = new();
        Task loading = screen.Import.LoadFileAsync(_ => slow.Task);

        screen.Import.Close();
        if (readFails)
        {
            slow.SetException(new System.IO.IOException());
        }
        else
        {
            slow.SetResult(Encoding.UTF8.GetBytes(File));
        }

        await loading.ConfigureAwait(true);

        Assert.Equal(ImportPhase.Closed, screen.Import.Phase);
        Assert.Empty(screen.Import.Lines);
    }

    [Fact]
    public async Task LoadFile_AnotherChosenMeanwhile_TheLaterOneWins()
    {
        MembersScreen screen = await _fake.ScreenAsync().ConfigureAwait(true);
        screen.Import.Open();
        TaskCompletionSource<byte[]> slow = new();
        Task first = screen.Import.LoadFileAsync(_ => slow.Task);

        await screen.Import.LoadFileAsync(Encoding.UTF8.GetBytes("name,email\nChi,chi@acme.vn")).ConfigureAwait(true);
        slow.SetResult(Encoding.UTF8.GetBytes(File));
        await first.ConfigureAwait(true);

        Assert.Equal("chi@acme.vn", Assert.Single(screen.Import.Lines).Email);
    }

    [Fact]
    public async Task Confirm_Fault_KeepsThePasswordThatMayBeInUse()
    {
        _answer = static _ => OpStatus.Fault;
        AccountImport import = await this.PreviewAsync().ConfigureAwait(true);

        await import.ConfirmAsync().ConfigureAwait(true);

        Assert.All(import.Items, static i => Assert.Equal(BulkState.Unsure, i.State));
        Assert.Equal(_sent[0].Password, import.PasswordOf(import.Items[0]));
    }

    [Fact]
    public async Task LoadFile_TooBig_OrListUnavailable_IsRefused()
    {
        MembersScreen screen = await _fake.ScreenAsync().ConfigureAwait(true);
        screen.Import.Open();

        await screen.Import.LoadFileAsync(new byte[AccountFileReader.MaxBytes + 1]).ConfigureAwait(true);
        Assert.Equal("Import_File_TooBig", screen.Import.ErrorKey);
        _fake.ListStatus = OpStatus.Unavailable;
        await screen.Import.LoadFileAsync(Encoding.UTF8.GetBytes(File)).ConfigureAwait(true);

        Assert.Equal("Error_Unavailable", screen.Import.ErrorKey);
        Assert.Empty(screen.Import.Lines);
    }

    private async Task<AccountImport> PreviewAsync()
    {
        MembersScreen screen = await _fake.ScreenAsync().ConfigureAwait(true);
        screen.Import.Open();
        await screen.Import.LoadFileAsync(Encoding.UTF8.GetBytes(File)).ConfigureAwait(true);
        return screen.Import;
    }
}
