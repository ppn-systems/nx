// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

// Opening a protected value: one press, one request, and the answer stays on the page for a short while only.
public sealed partial class StaffRecordScreen
{
    private StaffRevealed? _revealed;
    private ITimer? _revealTimer;
    private int _reveal;

    /// <summary>How long an opened value stays.</summary>
    public static TimeSpan RevealDuration { get; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets the opened value, or null.</summary>
    public StaffRevealed? Revealed
    {
        get
        {
            // Past its time it leaves the screen's memory too, whether or not the timer has run.
            if (_revealed is { } shown && _time.GetElapsedTime(shown.AnsweredAt) >= RevealDuration)
            {
                _revealed = null;
            }

            return _revealed;
        }
    }

    /// <summary>Gets the value being asked for, or <see cref="StaffProtectedField.NotGiven"/>.</summary>
    public StaffProtectedField Revealing { get; private set; }

    /// <summary>Gets the value the last refusal was about.</summary>
    public StaffProtectedField RevealRefused { get; private set; }

    /// <summary>Gets the localization key of why the last value was not opened, or null.</summary>
    public string? RevealErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether protected values may be opened at all.</summary>
    public bool CanReveal => _can(AdminPermissions.StaffRecordRead) && _can(AdminPermissions.StaffRecordReveal);

    /// <summary>Returns whether <paramref name="field"/> is offered to be opened.</summary>
    public bool MayReveal(StaffProtectedField field)
        => this.CanReveal && !this.IsEditing
            && this.Record is { Protection: StaffProtectionState.Available } record && record.RecordId != Guid.Empty
            && field switch
            {
                StaffProtectedField.IdNumber => record.Papers.HasIdNumber,
                StaffProtectedField.TaxCode => record.PayInsurance.HasTaxCode,
                StaffProtectedField.AccountNumber => record.PayInsurance.HasAccountNumber,
                StaffProtectedField.Salary => record.Pay.Any(static p => p.HasSalary),
                StaffProtectedField.NotGiven or _ => false,
            };

    /// <summary>
    /// Asks the server for one value, or for all salaries at once. The server writes each call to the activity log, so it
    /// is sent once: never again after a lost answer, and not while an answer is awaited.
    /// </summary>
    public async Task RevealAsync(StaffProtectedField field, CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.Revealing != StaffProtectedField.NotGiven || !this.MayReveal(field) || this.Record is not { } record)
        {
            return;
        }

        this.Hide();
        int asked = _reveal;
        this.Revealing = field;
        this.Changed?.Invoke();
        string? error;
        try
        {
            StaffRevealOutcome outcome = await client.RevealAsync(record.RecordId, field, ct).ConfigureAwait(false);
            if (asked != _reveal)
            {
                return;
            }

            if (outcome.Status == OpStatus.Ok && this.CanReveal)
            {
                _revealed = new StaffRevealed(field, outcome.Value, outcome.Salaries, record.Version, _time.GetTimestamp());
                _revealTimer = _time.CreateTimer(_ => this.Expire(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
                error = null;
            }
            else
            {
                error = outcome.Status == OpStatus.NotFound ? "Staff_Reveal_Nothing"
                    : outcome.Status == OpStatus.Unavailable ? "Staff_Reveal_Unavailable"
                    : ScreenErrors.ForStatus(outcome.Status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (asked != _reveal)
            {
                return;
            }

            error = ScreenErrors.ForException(ex);
        }

        this.Revealing = StaffProtectedField.NotGiven;
        this.RevealRefused = error is null ? StaffProtectedField.NotGiven : field;
        this.RevealErrorKey = error;
        this.Changed?.Invoke();
    }

    /// <summary>Drops the opened value; an answer on its way is dropped when it arrives.</summary>
    public void Hide()
    {
        _reveal++;
        _revealTimer?.Dispose();
        _revealTimer = null;
        bool shown = _revealed is not null || this.Revealing != StaffProtectedField.NotGiven || this.RevealErrorKey is not null;
        _revealed = null;
        this.Revealing = StaffProtectedField.NotGiven;
        this.RevealRefused = StaffProtectedField.NotGiven;
        this.RevealErrorKey = null;
        if (shown)
        {
            this.Changed?.Invoke();
        }
    }

    // By the time of the answer, so that a timer the browser holds back shortens nothing and lengthens nothing.
    private void Expire()
    {
        if (_revealTimer is not null && this.Revealed is null)
        {
            this.Hide();
            this.Changed?.Invoke();
        }
    }
}
