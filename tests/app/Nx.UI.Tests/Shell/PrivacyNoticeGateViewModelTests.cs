// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

public sealed class PrivacyNoticeGateViewModelTests
{
    private const string Scope = "0123456789abcdef";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly MemoryAckStore _store = new();
    private readonly FakeClient _client = new();

    [Fact]
    public async Task Evaluate_NotAcknowledged_BlocksWithRequiredState()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.False(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Required, vm.State);
        Assert.True(vm.IsBlocking);
        Assert.False(vm.IsAcceptChecked);
        Assert.Equal(PrivacyNoticeContent.CurrentVersion, vm.Version);
    }

    [Fact]
    public async Task Evaluate_Acknowledged_ReturnsTrueAndWritesLocalRecord()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion);
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.True(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
        PrivacyAckRecord? record = await _store.GetAsync(Scope).ConfigureAwait(true);
        Assert.Equal(new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, _time.GetUtcNow().ToUnixTimeMilliseconds()), record);
    }

    [Fact]
    public async Task Accept_WhenNotChecked_CommandDisabledAndNoServerCall()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        PrivacyNoticeGateViewModel vm = this.Create();
        _ = await vm.EvaluateAsync(Scope, true).ConfigureAwait(true);

        Assert.False(vm.AcceptCommand.CanExecute(null));
        vm.AcceptCommand.Execute(null);
        Assert.Empty(_client.Acknowledged);

        vm.IsAcceptChecked = true;
        Assert.True(vm.AcceptCommand.CanExecute(null));
    }

    [Fact]
    public async Task Accept_Ok_ClearsGateStoresLocalRecordAndRaisesCleared()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        PrivacyNoticeGateViewModel vm = this.Create();
        int cleared = 0;
        vm.Cleared += _ => cleared++;
        _ = await vm.EvaluateAsync(Scope, true).ConfigureAwait(true);
        vm.IsAcceptChecked = true;

        await vm.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
        Assert.Equal(1, cleared);
        Assert.Equal([PrivacyNoticeContent.CurrentVersion], _client.Acknowledged);
        Assert.Equal(new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, _time.GetUtcNow().ToUnixTimeMilliseconds()), await _store.GetAsync(Scope).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_ServerFailure_StaysRequiredShowsErrorAndStoresNothing()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        _client.AckResult = OpStatus.Unavailable;
        PrivacyNoticeGateViewModel vm = this.Create();
        _ = await vm.EvaluateAsync(Scope, true).ConfigureAwait(true);
        vm.IsAcceptChecked = true;

        await vm.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(PrivacyNoticeGateState.Required, vm.State);
        Assert.Equal(vm.L.PrivacyNoticeError, vm.ErrorMessage);
        Assert.Null(await _store.GetAsync(Scope).ConfigureAwait(true));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Evaluate_MemberOfVersion1_IsAskedAgainAndThenNot()
    {
        await _store.SaveAsync(Scope, new PrivacyAckRecord(1, 5)).ConfigureAwait(true);
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 1);
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.False(await vm.IsLocallyAcknowledgedAsync(Scope).ConfigureAwait(true));
        Assert.False(await vm.EvaluateAsync(Scope, false).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Required, vm.State);
        Assert.Empty(_client.Acknowledged);

        vm.IsAcceptChecked = true;
        await vm.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal([2], _client.Acknowledged);

        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 2);
        Assert.True(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
        Assert.True(await vm.IsLocallyAcknowledgedAsync(Scope).ConfigureAwait(true));
    }

    [Fact]
    public async Task Evaluate_StatusNull_LocallyAcknowledged_DoesNotBlock()
    {
        await _store.SaveAsync(Scope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 5)).ConfigureAwait(true);
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.True(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
    }

    [Fact]
    public async Task Evaluate_StatusNull_NoLocalRecord_FreshSignIn_ShowsFailedAndBlocks()
    {
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.False(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Failed, vm.State);
        Assert.True(vm.IsBlocking);

        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion);
        await vm.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
    }

    [Fact]
    public async Task Evaluate_StatusNull_BackgroundRecheck_NeverBlocksNewlyOffline()
    {
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.True(await vm.RecheckAsync(Scope).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
    }

    [Fact]
    public async Task Evaluate_ServerVersionNewerThanApp_ShowsUpdateRequiredAndNeverAcknowledges()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion + 1, 0);
        PrivacyNoticeGateViewModel vm = this.Create();

        Assert.False(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.UpdateRequired, vm.State);
        Assert.False(vm.AcceptCommand.CanExecute(null));
        vm.IsAcceptChecked = true;
        Assert.False(vm.AcceptCommand.CanExecute(null));
        Assert.Empty(_client.Acknowledged);
    }

    [Fact]
    public async Task Evaluate_NoClientForScope_ReturnsTrue()
    {
        PrivacyNoticeGateViewModel vm = new(new LocalizationService(), _store, new Source(null), _time);

        Assert.True(await vm.EvaluateAsync(Scope, true).ConfigureAwait(true));
        Assert.Equal(PrivacyNoticeGateState.Hidden, vm.State);
    }

    [Fact]
    public async Task Accept_DoesNotLogOrExposeScopeKeyEmailOrExceptionText()
    {
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        _client.AckThrows = new InvalidOperationException("failed for someone@example.test");
        PrivacyNoticeGateViewModel vm = this.Create();
        _ = await vm.EvaluateAsync(Scope, true).ConfigureAwait(true);
        vm.IsAcceptChecked = true;

        await vm.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

        string[] shown = [vm.ErrorMessage, vm.VersionText, vm.State.ToString()];
        foreach (string text in shown)
        {
            Assert.DoesNotContain("someone@example.test", text, StringComparison.Ordinal);
            Assert.DoesNotContain(Scope, text, StringComparison.Ordinal);
            Assert.DoesNotContain("failed for", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TwoScopes_RecheckOfB_DoesNotHideOrAnswerPendingGateOfA_AndAcceptWritesOnlyA()
    {
        const string scopeB = "fedcba9876543210";
        FakeClient clientB = new() { Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion) };
        _client.Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0);
        PrivacyNoticeGateViewModel vm = new(new LocalizationService(), _store, new MultiSource((Scope, _client), (scopeB, clientB)), _time);
        _ = await vm.EvaluateAsync(Scope, true).ConfigureAwait(true);
        Assert.Equal(PrivacyNoticeGateState.Required, vm.State);

        Assert.True(await vm.RecheckAsync(scopeB).ConfigureAwait(true));

        Assert.Equal(PrivacyNoticeGateState.Required, vm.State);
        Assert.Null(await _store.GetAsync(scopeB).ConfigureAwait(true));

        vm.IsAcceptChecked = true;
        await vm.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal([PrivacyNoticeContent.CurrentVersion], _client.Acknowledged);
        Assert.Empty(clientB.Acknowledged);
        Assert.NotNull(await _store.GetAsync(Scope).ConfigureAwait(true));
        Assert.Null(await _store.GetAsync(scopeB).ConfigureAwait(true));
    }

    [Fact]
    public async Task IsLocallyAcknowledged_NoClient_FailsClosed()
    {
        await _store.SaveAsync(Scope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 5)).ConfigureAwait(true);
        PrivacyNoticeGateViewModel vm = new(new LocalizationService(), _store, new Source(null), _time);

        Assert.False(await vm.IsLocallyAcknowledgedAsync(Scope).ConfigureAwait(true));
    }

    private PrivacyNoticeGateViewModel Create(int appVersion = PrivacyNoticeContent.CurrentVersion)
        => new(new LocalizationService(), _store, new Source(_client), _time, appVersion);

    internal sealed class MemoryAckStore : IPrivacyAckStore
    {
        private readonly ConcurrentDictionary<string, PrivacyAckRecord> _records = new();

        public Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(_records.TryGetValue(scopeKey, out PrivacyAckRecord? r) ? r : null);

        public Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default)
        {
            _ = _records.AddOrUpdate(scopeKey, record, (_, old) => record.Version > old.Version ? record : old);
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeClient : IPrivacyNoticeClient
    {
        public PrivacyNoticeStatus? Status { get; set; }

        public OpStatus AckResult { get; set; } = OpStatus.Ok;

        public Exception? AckThrows { get; set; }

        public List<int> Acknowledged { get; } = [];

        public Task<PrivacyNoticeStatus?> GetStatusAsync(CancellationToken ct = default) => Task.FromResult(this.Status);

        public Task<OpStatus> AcknowledgeAsync(int version, CancellationToken ct = default)
        {
            this.Acknowledged.Add(version);
            return this.AckThrows is not null ? Task.FromException<OpStatus>(this.AckThrows) : Task.FromResult(this.AckResult);
        }
    }

    internal sealed class Source(IPrivacyNoticeClient? client) : IPrivacyNoticeClientSource
    {
        public IPrivacyNoticeClient? Find(string scopeKey) => client;

        public void Release(IWorkspaceSession session)
        {
        }
    }

    internal sealed class MultiSource(params (string Scope, IPrivacyNoticeClient Client)[] entries) : IPrivacyNoticeClientSource
    {
        public IPrivacyNoticeClient? Find(string scopeKey)
        {
            foreach ((string scope, IPrivacyNoticeClient client) in entries)
            {
                if (scope == scopeKey)
                {
                    return client;
                }
            }

            return null;
        }

        public void Release(IWorkspaceSession session)
        {
        }
    }
}
