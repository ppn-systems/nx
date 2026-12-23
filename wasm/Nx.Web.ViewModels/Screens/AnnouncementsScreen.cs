// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/announcements</c> page: the organization's announcements, the editor with its preview, and the
/// confirmation before one is ended or withdrawn. The server checks every rule again.
/// </summary>
public sealed class AnnouncementsScreen : IDisposable
{
    /// <summary>Longest accepted title.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>Longest accepted text.</summary>
    public const int MaxBodyLength = 2000;

    /// <summary>Most days between start and end.</summary>
    public const int MaxDurationDays = 90;

    /// <summary>The format a <c>datetime-local</c> input reads and writes.</summary>
    public const string InputFormat = "yyyy-MM-ddTHH:mm";

    private static readonly string[] s_inputFormats = [InputFormat, "yyyy-MM-ddTHH:mm:ss"];

    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IAnnouncementSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private List<ManagedAnnouncementSnapshot> _items = [];
    private IAnnouncementSocketClient? _attached;
    private IDisposable? _subscription;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live announcement client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="time">The clock a draft's times are judged by.</param>
    /// <param name="zone">The browser's time zone, in which times are typed.</param>
    public AnnouncementsScreen(Func<IAnnouncementSocketClient?> client, Func<string, bool> can, TimeProvider time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(zone);
        _client = client;
        _can = can;
        _time = time;
        _zone = zone;
    }

    /// <summary>Raised when a change push arrived.</summary>
    public event Action? Changed;

    /// <summary>Gets the announcements that have not started.</summary>
    public IReadOnlyList<ManagedAnnouncementSnapshot> Planned => this.In(AnnouncementState.Planned);

    /// <summary>Gets the announcements members see now.</summary>
    public IReadOnlyList<ManagedAnnouncementSnapshot> Active => this.In(AnnouncementState.Active);

    /// <summary>Gets the announcements that ended or were withdrawn.</summary>
    public IReadOnlyList<ManagedAnnouncementSnapshot> Past
        => [.. _items.Where(static a => a.State is AnnouncementState.Ended or AnnouncementState.Withdrawn)];

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether older announcements can be asked for.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets a value indicating whether older announcements are on their way.</summary>
    public bool IsLoadingMore { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the member may send and change announcements.</summary>
    public bool CanManage => _can(AdminPermissions.AnnouncementManage);

    /// <summary>Gets the open editor, or null.</summary>
    public AnnouncementDraftForm? Draft { get; private set; }

    /// <summary>Gets what is shown before sending, or null while the editor shows its fields.</summary>
    public AnnouncementText? Preview { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey { get; private set; }

    /// <summary>Gets the announcement about to be ended or withdrawn, or null.</summary>
    public ManagedAnnouncementSnapshot? Pending { get; private set; }

    /// <summary>Gets a value indicating whether <see cref="Pending"/> is to be withdrawn rather than ended.</summary>
    public bool PendingWithdraw { get; private set; }

    /// <summary>Gets the localization key of why it was not ended or withdrawn, or null.</summary>
    public string? PendingErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Subscribes to changes and loads the first page with one request.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IAnnouncementSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        this.Attach(client);
        this.IsLoadingMore = false;
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                (OpStatus status, IReadOnlyList<ManagedAnnouncementSnapshot> rows, bool hasMore) =
                    await client.ListAnnouncementsAsync(null, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    _items = [.. rows];
                    this.HasMore = hasMore;
                    this.IsLoaded = true;
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Appends the next page of older announcements.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        IAnnouncementSocketClient? client = _client();
        if (client is null || !this.HasMore || this.IsLoading || this.IsLoadingMore || _items.Count == 0)
        {
            return;
        }

        long ticket = _loads.Begin();
        this.IsLoadingMore = true;
        this.ListErrorKey = null;
        try
        {
            (OpStatus status, IReadOnlyList<ManagedAnnouncementSnapshot> rows, bool hasMore) =
                await client.ListAnnouncementsAsync(_items[^1], ct).ConfigureAwait(false);
            if (!_loads.IsCurrent(ticket))
            {
                return;
            }

            if (status == OpStatus.Ok)
            {
                _items = [.. _items, .. rows.Where(row => _items.All(a => a.AnnouncementId != row.AnnouncementId))];
                this.HasMore = hasMore;
            }
            else
            {
                this.ListErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (_loads.IsCurrent(ticket))
            {
                this.ListErrorKey = ScreenErrors.ForException(ex);
            }
        }
        finally
        {
            if (_loads.IsCurrent(ticket))
            {
                this.IsLoadingMore = false;
            }
        }
    }

    /// <summary>Opens the editor for a new announcement that ends a week from now.</summary>
    public void OpenCreate()
    {
        DateTimeOffset now = _time.GetUtcNow();
        this.Open(new AnnouncementDraftForm
        {
            StartText = this.ToInput(now.AddHours(1)),
            EndText = this.ToInput(now.AddDays(7)),
        });
    }

    /// <summary>Opens the editor for an announcement that has not started.</summary>
    public void OpenEdit(ManagedAnnouncementSnapshot announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        this.Open(new AnnouncementDraftForm
        {
            Original = announcement,
            Title = announcement.Title,
            Body = announcement.Body,
            IsImportant = announcement.Level == AnnouncementLevel.Important,
            StartsNow = false,
            StartText = this.ToInput(announcement.StartsAt),
            EndText = this.ToInput(announcement.EndsAt),
        });
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor()
    {
        this.Draft = null;
        this.Preview = null;
        this.EditorErrorKey = null;
    }

    /// <summary>Checks what was typed and, when it can be sent, shows how members will see it.</summary>
    public bool ShowPreview()
    {
        if (this.Draft is not { } draft || this.IsBusy)
        {
            return false;
        }

        this.Preview = this.Check(draft, out string? error);
        this.EditorErrorKey = error;
        return this.Preview is not null;
    }

    /// <summary>Goes from the preview back to the fields.</summary>
    public void BackToFields()
    {
        this.Preview = null;
        this.EditorErrorKey = null;
    }

    /// <summary>Sends the previewed announcement; on failure the editor stays open with what was typed.</summary>
    public async Task<bool> SendAsync(CancellationToken ct = default)
    {
        IAnnouncementSocketClient? client = _client();
        AnnouncementDraftForm? draft = this.Draft;
        if (client is null || draft is null || this.Preview is null || this.IsBusy)
        {
            return false;
        }

        // Time has passed since the preview was opened.
        AnnouncementText? text = this.Check(draft, out string? error);
        if (text is null)
        {
            this.Preview = null;
            this.EditorErrorKey = error;
            return false;
        }

        OpStatus answered = OpStatus.Ok;
        bool sent = await _command.RunAsync(
            async () => answered = draft.Original is { } original
                ? await client.UpdateAnnouncementAsync(original.AnnouncementId, text, original.UpdatedAt, ct).ConfigureAwait(false)
                : await client.CreateAnnouncementAsync(text, ct).ConfigureAwait(false),
            k => this.EditorErrorKey = k,
            ct,
            Explain).ConfigureAwait(false);
        if (sent)
        {
            this.CloseEditor();
            await this.LoadAsync(ct).ConfigureAwait(false);
            return true;
        }

        // It started, was withdrawn or was corrected by somebody else meanwhile: the list behind the editor must show that.
        if (answered == OpStatus.Stale)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
            this.Rebase(draft);
        }

        return false;
    }

    /// <summary>Asks to confirm ending an active announcement now.</summary>
    public void RequestEnd(ManagedAnnouncementSnapshot announcement) => this.Request(announcement, false);

    /// <summary>Asks to confirm withdrawing a planned or active announcement.</summary>
    public void RequestWithdraw(ManagedAnnouncementSnapshot announcement) => this.Request(announcement, true);

    /// <summary>Closes the confirmation.</summary>
    public void CancelPending()
    {
        this.Pending = null;
        this.PendingErrorKey = null;
    }

    /// <summary>Ends or withdraws the confirmed announcement.</summary>
    public async Task<bool> ConfirmPendingAsync(CancellationToken ct = default)
    {
        IAnnouncementSocketClient? client = _client();
        ManagedAnnouncementSnapshot? announcement = this.Pending;
        if (client is null || announcement is null || this.IsBusy)
        {
            return false;
        }

        bool withdraw = this.PendingWithdraw;
        OpStatus answered = OpStatus.Ok;
        bool done = await _command.RunAsync(
            async () => answered = withdraw
                ? await client.WithdrawAnnouncementAsync(announcement.AnnouncementId, ct).ConfigureAwait(false)
                : await client.EndAnnouncementAsync(announcement.AnnouncementId, ct).ConfigureAwait(false),
            k => this.PendingErrorKey = k,
            ct,
            Explain).ConfigureAwait(false);
        if (done)
        {
            this.CancelPending();
        }

        if (done || answered == OpStatus.Stale)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
        }

        return done;
    }

    /// <inheritdoc />
    public void Dispose() => _subscription?.Dispose();

    private static string Explain(OpStatus status)
        => status == OpStatus.Conflict ? "Announcements_Error_Limit"
            : status == OpStatus.Stale ? "Announcements_Error_Stale"
            : ScreenErrors.ForStatus(status);

    // Still planned: somebody else corrected it. The typed text stays, and sending it again is a decision to replace theirs.
    private void Rebase(AnnouncementDraftForm draft)
    {
        if (draft.Original is { } seen
            && _items.FirstOrDefault(a => a.AnnouncementId == seen.AnnouncementId) is { State: AnnouncementState.Planned } now
            && now.UpdatedAt != seen.UpdatedAt)
        {
            draft.Original = now;
            this.EditorErrorKey = "Announcements_Error_Changed";
        }
    }

    private IReadOnlyList<ManagedAnnouncementSnapshot> In(AnnouncementState state)
        => [.. _items.Where(a => a.State == state).OrderBy(static a => a.StartsAt)];

    private void Open(AnnouncementDraftForm draft)
    {
        this.Draft = draft;
        this.Preview = null;
        this.EditorErrorKey = null;
    }

    private void Request(ManagedAnnouncementSnapshot announcement, bool withdraw)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        this.Pending = announcement;
        this.PendingWithdraw = withdraw;
        this.PendingErrorKey = null;
    }

    private AnnouncementText? Check(AnnouncementDraftForm draft, out string? errorKey)
    {
        string title = draft.Title.Trim();
        string body = draft.Body.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (title.Length is < 1 or > MaxTitleLength)
        {
            errorKey = "Announcements_Error_Title";
            return null;
        }

        if (body.Length > MaxBodyLength)
        {
            errorKey = "Announcements_Error_Body";
            return null;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? start = null;
        if (!draft.StartsNow)
        {
            start = this.FromInput(draft.StartText);
            if (start is null)
            {
                errorKey = "Announcements_Error_Start";
                return null;
            }
        }

        if (this.FromInput(draft.EndText) is not { } end)
        {
            errorKey = "Announcements_Error_End";
            return null;
        }

        // A start in the past means now, as the server reads it.
        DateTimeOffset from = start is { } planned && planned > now ? planned : now;
        if (end <= from)
        {
            errorKey = "Announcements_Error_EndBeforeStart";
            return null;
        }

        if (end - from > TimeSpan.FromDays(MaxDurationDays))
        {
            errorKey = "Announcements_Error_TooLong";
            return null;
        }

        errorKey = null;
        return new AnnouncementText(title, body, draft.Level, start, end);
    }

    private string ToInput(DateTimeOffset instant)
        => TimeZoneInfo.ConvertTime(instant, _zone).ToString(InputFormat, CultureInfo.InvariantCulture);

    private DateTimeOffset? FromInput(string text)
    {
        if (!DateTime.TryParseExact(text, s_inputFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local)
            || local.Year is < 2000 or > 9000)
        {
            return null;
        }

        return new DateTimeOffset(local, _zone.GetUtcOffset(local));
    }

    private void Attach(IAnnouncementSocketClient client)
    {
        if (ReferenceEquals(client, _attached))
        {
            return;
        }

        _subscription?.Dispose();
        _attached = client;

        // The push says only that something changed; the page asks again.
        _subscription = client.SubscribeAnnouncementsChanged(() => this.Changed?.Invoke());
    }
}
