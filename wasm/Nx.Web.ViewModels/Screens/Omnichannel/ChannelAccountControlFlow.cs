// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Operations;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>Descriptor of one account-level platform operation shown in the admin portal.</summary>
public sealed record AccountOperationDescriptor(ChannelAccountOperationKind Kind, string TitleKey, bool UsesTargetId, bool UsesSecondaryValue, bool UsesTextValue, bool UsesNumberValue, bool UsesFlagValue, bool UsesItems);

/// <summary>Formatted result item shown in <see cref="ChannelAccountControlFlow"/>.</summary>
public sealed record AccountOperationResultItem(string PrimaryText, string SecondaryText, string DetailText, string BadgeText, long Count, long TimestampUnixMs, bool Enabled);

/// <summary>Admin portal flow for running account-level platform operations (profile, avatars, devices, labels, quick messages).</summary>
public sealed class ChannelAccountControlFlow : IDisposable
{
    private static readonly AccountOperationDescriptor[] s_catalog =
    [
        new(ChannelAccountOperationKind.FetchAccountInfo, "Channels_AcctOp_FetchAccountInfo", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.UpdateProfile, "Channels_AcctOp_UpdateProfile", false, true, true, true, false, false),
        new(ChannelAccountOperationKind.UpdateProfileBio, "Channels_AcctOp_UpdateProfileBio", false, false, true, false, false, false),
        new(ChannelAccountOperationKind.ListAvatars, "Channels_AcctOp_ListAvatars", false, false, false, true, false, false),
        new(ChannelAccountOperationKind.ChangeAccountAvatar, "Channels_AcctOp_ChangeAccountAvatar", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.ReuseAvatar, "Channels_AcctOp_ReuseAvatar", true, false, false, false, false, false),
        new(ChannelAccountOperationKind.DeleteAvatars, "Channels_AcctOp_DeleteAvatars", false, false, false, false, false, true),
        new(ChannelAccountOperationKind.ListLinkedDevices, "Channels_AcctOp_ListLinkedDevices", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.KeepAlive, "Channels_AcctOp_KeepAlive", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.RemoteLogout, "Channels_AcctOp_RemoteLogout", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.GetSettings, "Channels_AcctOp_GetSettings", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.UpdateSetting, "Channels_AcctOp_UpdateSetting", true, true, false, true, false, false),
        new(ChannelAccountOperationKind.UpdateActiveStatus, "Channels_AcctOp_UpdateActiveStatus", false, false, false, false, true, false),
        new(ChannelAccountOperationKind.ListProviderLabels, "Channels_AcctOp_ListProviderLabels", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.UpdateProviderLabels, "Channels_AcctOp_UpdateProviderLabels", false, true, true, true, false, true),
        new(ChannelAccountOperationKind.ListProviderQuickMessages, "Channels_AcctOp_ListProviderQuickMessages", false, false, false, false, false, false),
        new(ChannelAccountOperationKind.AddProviderQuickMessage, "Channels_AcctOp_AddProviderQuickMessage", true, false, true, false, false, false),
        new(ChannelAccountOperationKind.UpdateProviderQuickMessage, "Channels_AcctOp_UpdateProviderQuickMessage", true, true, true, false, false, false),
        new(ChannelAccountOperationKind.RemoveProviderQuickMessages, "Channels_AcctOp_RemoveProviderQuickMessages", false, false, false, false, false, true),
    ];

    private readonly Func<IChannelOperationSocketClient?> _operations;
    private IDisposable? _finishedSub;
    private IDisposable? _signalSub;

    /// <summary>Initializes a new <see cref="ChannelAccountControlFlow"/>.</summary>
    public ChannelAccountControlFlow(Func<IChannelOperationSocketClient?> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        _operations = operations;
    }

    /// <summary>Raised when any observable state changes.</summary>
    public event Action? Changed;

    /// <summary>Gets whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets whether a command is currently running.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the target account snapshot.</summary>
    public ChannelAccountSnapshot? Account { get; private set; }

    /// <summary>Gets the supported operations for the current account.</summary>
    public IReadOnlyList<AccountOperationDescriptor> AvailableOperations { get; private set; } = [];

    /// <summary>Gets or sets the selected operation kind.</summary>
    public ChannelAccountOperationKind SelectedKind { get; set; } = ChannelAccountOperationKind.FetchAccountInfo;

    /// <summary>Gets the descriptor for <see cref="SelectedKind"/>.</summary>
    public AccountOperationDescriptor? SelectedDescriptor
        => this.AvailableOperations.FirstOrDefault(o => o.Kind == this.SelectedKind);

    /// <summary>Gets or sets the target id argument.</summary>
    public string TargetId { get; set; } = string.Empty;

    /// <summary>Gets or sets the secondary value argument.</summary>
    public string SecondaryValue { get; set; } = string.Empty;

    /// <summary>Gets or sets the text argument.</summary>
    public string TextValue { get; set; } = string.Empty;

    /// <summary>Gets or sets the numeric argument.</summary>
    public long NumberValue { get; set; }

    /// <summary>Gets or sets the boolean flag argument.</summary>
    public bool FlagValue { get; set; }

    /// <summary>Gets or sets comma/newline-separated item ids.</summary>
    public string ItemsText { get; set; } = string.Empty;

    /// <summary>Gets the active command id.</summary>
    public Guid ActiveCommandId { get; private set; }

    /// <summary>Gets the localized error key, or <see langword="null"/>.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the latest summary text.</summary>
    public string SummaryText { get; private set; } = string.Empty;

    /// <summary>Gets the latest live signal text for the open account.</summary>
    public string LiveSignalText { get; private set; } = string.Empty;

    /// <summary>Gets the returned result items.</summary>
    public IReadOnlyList<AccountOperationResultItem> ResultItems { get; private set; } = [];

    /// <summary>Returns whether any account operation is supported for <paramref name="row"/>.</summary>
    public static bool SupportsAny(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ChannelCapabilities caps = ChannelCapabilitiesTable.For(row.Kind);
        return row.State == ChannelAccountState.Active
            && (caps.AccountProfileManagement || caps.ProviderLabels || caps.ProviderQuickMessages);
    }

    /// <summary>Opens the account control dialog for <paramref name="row"/>.</summary>
    public void Open(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ChannelCapabilities caps = ChannelCapabilitiesTable.For(row.Kind);
        this.AvailableOperations = [.. s_catalog.Where(op => IsSupported(caps, op.Kind))];
        if (this.AvailableOperations.Count == 0)
        {
            return;
        }

        this.Account = row;
        this.SelectedKind = this.AvailableOperations[0].Kind;
        this.TargetId = string.Empty;
        this.SecondaryValue = string.Empty;
        this.TextValue = string.Empty;
        this.NumberValue = 0;
        this.FlagValue = false;
        this.ItemsText = string.Empty;
        this.ActiveCommandId = Guid.Empty;
        this.ErrorKey = null;
        this.SummaryText = string.Empty;
        this.LiveSignalText = string.Empty;
        this.ResultItems = [];
        this.IsBusy = false;
        this.IsOpen = true;

        if (_operations() is { } client)
        {
            this.AttachSubscriptions(client);
        }

        this.Changed?.Invoke();
    }

    /// <summary>Closes the dialog.</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.IsBusy = false;
        this.DetachSubscriptions();
        this.Changed?.Invoke();
    }

    /// <summary>Runs the selected account operation.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Socket send failures are surfaced as a localized connection-lost message.")]
    public async Task RunAsync()
    {
        if (this.IsBusy || this.Account is null)
        {
            return;
        }

        IChannelOperationSocketClient? client = _operations();
        if (client is null)
        {
            this.ErrorKey = "Error_ConnectionLost";
            this.Changed?.Invoke();
            return;
        }

        this.AttachSubscriptions(client);
        this.IsBusy = true;
        this.ErrorKey = null;
        this.SummaryText = string.Empty;
        this.ResultItems = [];
        this.Changed?.Invoke();

        try
        {
            string[] items = ParseItems(this.ItemsText);
            ChannelOperationSnapshotOutcome outcome = await client.RunAccountOperationAsync(
                new ChannelAccountOperationRequest(
                    this.Account.ChannelAccountId,
                    this.SelectedKind,
                    this.TargetId.Trim(),
                    this.SecondaryValue.Trim(),
                    this.TextValue,
                    this.NumberValue,
                    this.FlagValue,
                    Guid.Empty,
                    items)).ConfigureAwait(false);

            if (outcome.Status != OpStatus.Ok || outcome.CommandId == Guid.Empty)
            {
                this.IsBusy = false;
                this.ErrorKey = outcome.Status == OpStatus.Forbidden ? "Error_Forbidden" : "Channels_AcctOp_Failed";
                this.Changed?.Invoke();
                return;
            }

            this.ActiveCommandId = outcome.CommandId;
            if (outcome.State != ChannelOperationState.Pending)
            {
                this.ApplyResult(outcome.State, outcome.SummaryCode, outcome.TextResult, outcome.NumberResult, outcome.AccountId, outcome.FailureReason, outcome.Items);
            }
            else
            {
                this.Changed?.Invoke();
            }
        }
        catch (Exception)
        {
            this.IsBusy = false;
            this.ErrorKey = "Error_ConnectionLost";
            this.Changed?.Invoke();
        }
    }

    /// <summary>Polls the active command once.</summary>
    public async Task RefreshResultAsync()
    {
        if (this.ActiveCommandId == Guid.Empty || _operations() is not { } client)
        {
            return;
        }

        ChannelOperationSnapshotOutcome outcome = await client.GetOperationResultAsync(this.ActiveCommandId).ConfigureAwait(false);
        if (outcome.Status == OpStatus.Ok && outcome.State != ChannelOperationState.Pending)
        {
            this.ApplyResult(outcome.State, outcome.SummaryCode, outcome.TextResult, outcome.NumberResult, outcome.AccountId, outcome.FailureReason, outcome.Items);
        }
    }

    private void AttachSubscriptions(IChannelOperationSocketClient client)
    {
        this.DetachSubscriptions();
        _finishedSub = client.SubscribeOperationFinished(snapshot =>
        {
            if (snapshot.CommandId != this.ActiveCommandId || snapshot.CommandId == Guid.Empty)
            {
                return;
            }

            this.ApplyResult(snapshot.State, snapshot.SummaryCode, snapshot.TextResult, snapshot.NumberResult, snapshot.AccountId, snapshot.FailureReason, snapshot.Items);
        });
        _signalSub = client.SubscribeLiveSignal(signal =>
        {
            if (this.Account is null || signal.ChannelAccountId != this.Account.ChannelAccountId)
            {
                return;
            }

            this.LiveSignalText = $"{signal.Kind} ({signal.SummaryCode}) @ {signal.OccurredAtUnixMs.ToString(CultureInfo.InvariantCulture)}";
            this.Changed?.Invoke();
        });
    }

    private void ApplyResult(
        ChannelOperationState state,
        string summaryCode,
        string textResult,
        long numberResult,
        Guid accountId,
        string failureReason,
        IReadOnlyList<ChannelOperationItemSnapshot> items)
    {
        this.IsBusy = false;
        if (state != ChannelOperationState.Succeeded)
        {
            this.ErrorKey = string.IsNullOrEmpty(failureReason) ? "Channels_AcctOp_Failed" : "Channels_AcctOp_Rejected";
            this.SummaryText = failureReason;
            this.ResultItems = [];
            this.Changed?.Invoke();
            return;
        }

        this.ErrorKey = null;
        string acctPart = accountId == Guid.Empty ? string.Empty : $" [{accountId:N}]";
        this.SummaryText = string.IsNullOrWhiteSpace(textResult)
            ? $"{summaryCode} ({numberResult.ToString(CultureInfo.InvariantCulture)}){acctPart}"
            : $"{summaryCode}: {textResult} ({numberResult.ToString(CultureInfo.InvariantCulture)}){acctPart}";
        this.ResultItems = [.. items.Select(MapItem)];
        this.Changed?.Invoke();
    }

    private static AccountOperationResultItem MapItem(ChannelOperationItemSnapshot item)
    {
        string primary = string.IsNullOrWhiteSpace(item.Title) ? item.Id : $"{item.Title} ({item.Id})";
        string secondary = string.IsNullOrWhiteSpace(item.SecondaryId) ? item.Subtitle : $"{item.Subtitle} [{item.SecondaryId}]";
        return new AccountOperationResultItem(primary, secondary, item.Detail, item.Badge, item.Count, item.TimestampUnixMs, item.Enabled);
    }

    private static bool IsSupported(ChannelCapabilities caps, ChannelAccountOperationKind kind)
#pragma warning disable IDE0072 // Exhaustive over ChannelAccountOperationKind ranges.
        => kind switch
        {
            >= ChannelAccountOperationKind.FetchAccountInfo and <= ChannelAccountOperationKind.UpdateActiveStatus => caps.AccountProfileManagement,
            >= ChannelAccountOperationKind.ListProviderLabels and <= ChannelAccountOperationKind.UpdateProviderLabels => caps.ProviderLabels,
            >= ChannelAccountOperationKind.ListProviderQuickMessages and <= ChannelAccountOperationKind.RemoveProviderQuickMessages => caps.ProviderQuickMessages,
            _ => false,
        };
#pragma warning restore IDE0072

    private static string[] ParseItems(string raw)
        => string.IsNullOrWhiteSpace(raw)
            ? []
            : [.. raw.Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private void DetachSubscriptions()
    {
        _finishedSub?.Dispose();
        _finishedSub = null;
        _signalSub?.Dispose();
        _signalSub = null;
    }

    /// <inheritdoc />
    public void Dispose() => this.DetachSubscriptions();
}
