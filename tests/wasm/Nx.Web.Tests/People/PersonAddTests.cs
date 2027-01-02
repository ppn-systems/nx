// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Tests.StaffRecords;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>Adding a person: an empty password makes a person without an account, a typed one an account.</summary>
public sealed class PersonAddTests
{
    private readonly FakeStaffRecords _staff = new(Substitute.For<IStaffRecordSocketClient>());
    private readonly IMemberSocketClient _members = Substitute.For<IMemberSocketClient>();
    private Func<string, bool> _can = static _ => true;
    private bool _admin = true;

    public PersonAddTests()
        => this.Provisions(OpStatus.Ok);

    [Fact]
    public async Task AnEmptyPassword_MakesAPersonWithoutAnAccount_AndAnEmailIsOptional()
    {
        PersonAddForm form = this.Open("Lan Nguyen");

        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.Equal(added.RecordId, Assert.Single(this._staff.Records).RecordId);
        _ = this._staff.Client.Received(1).CreateAsync(added.RecordId, "Lan Nguyen", string.Empty, Arg.Any<CancellationToken>());
        Assert.Empty(this._members.ReceivedCalls());
    }

    [Fact]
    public async Task ATypedPassword_ProvisionsAnAccountOnly_AsAMemberWhoMustChangeIt()
    {
        PersonAddForm form = this.Open("Lan Nguyen", "lan@acme.test", "secret password");

        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.NotEqual(Guid.Empty, added.AccountId);
        _ = this._members.Received(1).ProvisionMemberAsync(
            "lan@acme.test", "Lan Nguyen", "secret password", true,
            Arg.Is<RoleGrantWire[]>(r => r.Length == 1 && r[0].Slug == "member"), Arg.Any<CancellationToken>());
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().CreateAsync(default, default!, default!, default);
        Assert.Equal(string.Empty, form.Password);
    }

    [Theory]
    [InlineData("", "", "", "Staff_Error_Name")]
    [InlineData("Lan", "", "   ", "Person_Error_BlankPassword")]
    [InlineData("Lan", "", "secret password", "Person_Error_EmailNeeded")]
    [InlineData("Lan", "not-an-address", "secret password", "Person_Error_Email")]
    [InlineData("Lan", "not-an-address", "", "Person_Error_Email")]
    [InlineData("Lan Nguyen Thi Minh Khai Phuong Thao Ngoc Anh Bao Chau Thanh Truc Quynh Huong Giang", "lan@acme.test", "secret password", "Person_Error_NameLong")]
    public async Task WhatIsMissingOrWrong_IsSaid_AndNothingIsSent(string name, string email, string password, string key)
    {
        PersonAddForm form = this.Open(name, email, password);

        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));

        Assert.Equal(key, form.ErrorKey);
        Assert.Empty(this._staff.Client.ReceivedCalls());
        Assert.Empty(this._members.ReceivedCalls());
    }

    [Theory]
    [InlineData(OpStatus.Conflict)]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Invalid)]
    public async Task AfterARefusalOrALostAnswer_ThePressWithoutTyping_SendsNothing_AndADeliberateChoiceAddsWithoutASignIn(OpStatus answer)
    {
        this.Provisions(answer);
        PersonAddForm form = this.Open("Lan", "lan@acme.test", "secret password");
        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));
        Assert.Equal(answer == OpStatus.Conflict ? FormField.Email : FormField.None, form.FieldInError);
        this._members.ClearReceivedCalls();
        this._staff.Client.ClearReceivedCalls();

        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));

        Assert.Equal("Person_Error_PasswordAgain", form.ErrorKey);
        Assert.True(form.ChoseSignIn);
        Assert.Empty(this._members.ReceivedCalls());
        Assert.Empty(this._staff.Client.ReceivedCalls());

        form.DropSignIn();
        // The first press searches again after a lost answer; nothing is there, so it goes on.
        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        _ = Assert.Single(this._staff.Records);
        Assert.Empty(this._members.ReceivedCalls());
    }

    [Fact]
    public async Task ChoosingNoSignInByTheLink_LeavesTheTypedEmailOut()
    {
        PersonAddForm form = this.Open("Lan", "lan@acme.test");

        form.DropSignIn();
        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.Equal(string.Empty, Assert.Single(this._staff.Records).Personal.Email);
    }

    [Fact]
    public async Task ALostAnswerWithoutAPassword_SentAgain_LeavesOnePersonWithTheLastValues()
    {
        int sends = 0;
        _ = this._staff.Client.CreateAsync(default, default!, default!, default).ReturnsForAnyArgs(call =>
        {
            // The server stores the first send and its answer is lost.
            if (++sends == 1 && call.ArgAt<string?>(1) is { } name)
            {
                Guid id = call.ArgAt<Guid>(0);
                this._staff[id] = FakeStaffRecords.Snapshot(id, name);
                return Task.FromResult(OpStatus.Fault);
            }

            return Task.FromResult(OpStatus.Ok);
        });
        PersonAddForm form = this.Open("Lan");
        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));

        form.Name = "Mai";
        form.Email = "mai@acme.test";
        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.Equal(("Mai", "mai@acme.test"), (this._staff[added.RecordId].Personal.Name, this._staff[added.RecordId].Personal.Email));
        _ = Assert.Single(this._staff.Records);
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task APasswordTypedAfterALostAnswer_GivesThatSamePersonTheSignIn()
    {
        int sends = 0;
        _ = this._staff.Client.CreateAsync(default, default!, default!, default).ReturnsForAnyArgs(call =>
        {
            if (++sends == 1 && call.ArgAt<string?>(1) is { } name)
            {
                Guid id = call.ArgAt<Guid>(0);
                StaffRecordSnapshot record = FakeStaffRecords.Snapshot(id, name);
                this._staff[id] = record with { Personal = record.Personal with { Email = call.ArgAt<string>(2) } };
            }

            return Task.FromResult(OpStatus.Fault);
        });
        PersonAddForm form = this.Open("Lan", "lan@acme.test");
        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));

        form.Password = "secret password";
        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.Equal(added.RecordId, Assert.Single(this._staff.Records).RecordId);
        Assert.Equal(added.AccountId, this._staff[added.RecordId].AccountMemberId);
        Assert.Empty(this._members.ReceivedCalls());
    }

    [Fact]
    public async Task AnAccountMadeByALostSend_IsFound_AndNoSecondIsMade()
    {
        Guid account = Guid.CreateVersion7();
        int sends = 0;
        _ = this._members.ProvisionMemberAsync(default!, default!, default!, default, default!, default).ReturnsForAnyArgs(_ =>
        {
            if (++sends == 1)
            {
                this._staff.Accounts.Add(new AdminMemberSnapshot(account, "Lan", "lan@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
            }

            return Task.FromResult((OpStatus.Unavailable, Guid.Empty, 0));
        });
        PersonAddForm form = this.Open("Lan", "lan@acme.test", "secret password");
        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));

        form.Password = "another password";
        PersonAdded? added = await form.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(added);
        Assert.Equal(account, added.AccountId);
        Assert.True(added.FirstPasswordCounts);
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task SomebodyOfThatName_IsShownFirst_AndASecondPressAdds()
    {
        _ = this._staff.Add("Lan");
        PersonAddForm form = this.Open("Lan");

        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));
        _ = Assert.Single(form.Matches);
        Assert.NotNull(await form.SubmitAsync().ConfigureAwait(true));

        Assert.Equal(2, this._staff.Records.Count);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ASignInNeedsTheRightAndTheRank_AlsoWhenTheyGoWhileTheFormIsOpen(bool creates, bool admin)
    {
        PersonAddForm form = this.Open("Lan", "lan@acme.test", "secret password");
        this._can = creates ? this._can : static node => node != AdminPermissions.MemberCreate;
        this._admin = admin;

        form.FollowRights();

        Assert.False(form.CanSignIn);
        Assert.Equal(string.Empty, form.Password);
        Assert.Equal("Person_Error_NeedsAdmin", form.ErrorKey);
        Assert.Null(await form.SubmitAsync().ConfigureAwait(true));
        Assert.Empty(this._members.ReceivedCalls());
        Assert.Empty(this._staff.Records);

        this._can = static _ => true;
        this._admin = true;
        Assert.True(form.CanSignIn);
    }

    [Fact]
    public async Task ClosingTheForm_LeavesNoPassword()
    {
        TaskCompletionSource<(OpStatus, Guid, int)> held = new();
        _ = this._members.ProvisionMemberAsync(default!, default!, default!, default, default!, default).ReturnsForAnyArgs(held.Task);
        PersonAddForm form = this.Open("Lan", "lan@acme.test", "secret password");
        Task<PersonAdded?> sending = form.SubmitAsync();

        form.Close();
        held.SetResult((OpStatus.Ok, Guid.CreateVersion7(), 0));

        Assert.Null(await sending.ConfigureAwait(true));
        Assert.Equal((string.Empty, string.Empty, string.Empty, false), (form.Name, form.Email, form.Password, form.IsOpen));
    }

    private void Provisions(OpStatus status)
        => _ = this._members.ProvisionMemberAsync(default!, default!, default!, default, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((status, status == OpStatus.Ok ? Guid.CreateVersion7() : Guid.Empty, 0)));

    private PersonAddForm Open(string name, string email = "", string password = "")
    {
        PersonAddForm form = new(() => this._staff.Client, () => this._members, node => this._can(node), () => this._admin);
        form.Open();
        form.Name = name;
        form.Email = email;
        form.Password = password;
        return form;
    }
}
