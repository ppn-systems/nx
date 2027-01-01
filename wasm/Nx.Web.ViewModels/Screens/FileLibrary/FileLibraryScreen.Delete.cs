// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>What the member is asked to confirm: the files as they were on the page when "delete" was pressed.</summary>
/// <param name="Files">The files.</param>
/// <param name="Bytes">Their size together.</param>
/// <param name="PrivateCount">How many are of private channels and 1-1 messages.</param>
/// <param name="HasCustomerFiles">Whether some are of customer conversations, whose platform keeps its own copy.</param>
/// <param name="FromDetail">Whether the open file asked.</param>
public sealed record LibraryDeletionRequest(IReadOnlyList<Guid> Files, long Bytes, int PrivateCount, bool HasCustomerFiles, bool FromDetail);

// Choosing files and deleting them. Only with both rights; without the second one nothing here does anything.
public sealed partial class FileLibraryScreen
{
    /// <summary>From this many files on, the number is typed before they go.</summary>
    public const int TypeNumberFrom = 20;

    // Files the server said are gone: a page that was already on its way does not bring them back.
    private readonly HashSet<Guid> _gone = [];
    private int _openAt;

    /// <summary>Gets a value indicating whether the member may delete files.</summary>
    public bool CanDelete => this.CanRead && _can(AdminPermissions.FileLibraryDelete);

    /// <summary>Gets the files chosen.</summary>
    public LibraryChoice Choice { get; } = new();

    /// <summary>Gets the run of deletion, idle until confirmed.</summary>
    public LibraryDeletionRun Run { get; }

    /// <summary>Gets what the open dialog asks about, or null when there is no dialog.</summary>
    public LibraryDeletionRequest? Deletion { get; private set; }

    /// <summary>Gets or sets a value indicating whether forwarded copies go too.</summary>
    public bool WithCopies { get; set; }

    /// <summary>Gets or sets the number the member typed to confirm.</summary>
    public string TypedNumber { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the number must be typed.</summary>
    public bool MustTypeNumber => this.Deletion?.Files.Count >= TypeNumberFrom;

    /// <summary>Gets a value indicating whether the confirming press does something now.</summary>
    public bool CanConfirm
        => this.Deletion is { } request && this.CanDelete && !this.Run.IsRunning && this.Run.End is null
            && (!this.MustTypeNumber
                || string.Equals(this.TypedNumber.Trim(), request.Files.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

    /// <summary>Ticks or unticks a card; with Shift, a row of cards.</summary>
    public void Press(LibraryFileSnapshot file, bool shift)
    {
        if (this.CanDelete && this.Deletion is null)
        {
            this.Choice.Press(file, shift, _files);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Chooses every file on the page that can be deleted, up to the most at once.</summary>
    public void ChooseAll()
    {
        if (this.CanDelete && this.Deletion is null)
        {
            this.Choice.All(_files);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Unticks every card.</summary>
    public void ClearChoice()
    {
        this.Choice.Clear();
        this.Changed?.Invoke();
    }

    /// <summary>"Delete" of the bar: asks about the chosen files. Nothing is sent.</summary>
    public void AskDelete()
    {
        if (this.CanDelete && this.Deletion is null && this.Choice.Count > 0)
        {
            this.Ask([.. _files.Where(f => this.Choice.Has(f.ObjectId))], fromDetail: false);
        }
    }

    /// <summary>"Delete file" of the open file: asks about it. Nothing is sent.</summary>
    public void AskDeleteOpen()
    {
        if (this.CanDelete && this.Deletion is null && this.Selected is { } file && LibraryRules.CanDeleteHere(file))
        {
            this.Ask([file], fromDetail: true);
        }
    }

    /// <summary>The confirming press: deletes what the dialog named, then reads the figures again.</summary>
    public async Task ConfirmDeleteAsync(CancellationToken ct = default)
    {
        if (!this.CanConfirm || this.Deletion is not { } request)
        {
            return;
        }

        _openAt = request.FromDetail ? this.Index : -1;
        await this.Run.RunAsync(request.Files, this.WithCopies).ConfigureAwait(false);

        // Dropped on the way: the page was left or the right is gone.
        if (!ReferenceEquals(this.Deletion, request))
        {
            return;
        }

        Task figures = this.LoadFiguresAsync(ct);
        await this.FillAsync(ct).ConfigureAwait(false);
        await this.AfterOpenFileAsync(request, ct).ConfigureAwait(false);
        await figures.ConfigureAwait(false);
    }

    /// <summary>Closes the dialog. While files are being deleted it stays.</summary>
    public void CloseDeletion()
    {
        if (this.Deletion is not null && !this.Run.IsRunning)
        {
            this.Deletion = null;
            this.Run.Reset();
            this.Changed?.Invoke();
        }
    }

    /// <summary>The right to delete is gone, or the list is: choice and dialog go, and nothing more is sent.</summary>
    public void DropDeletion()
    {
        this.Choice.Clear();
        this.Deletion = null;
        this.Run.Reset();
        this.TypedNumber = string.Empty;
        this.WithCopies = false;
        this.Changed?.Invoke();
    }

    private void Ask(IReadOnlyList<LibraryFileSnapshot> files, bool fromDetail)
    {
        this.Run.Reset();
        this.WithCopies = false;
        this.TypedNumber = string.Empty;
        this.Deletion = new LibraryDeletionRequest(
            [.. files.Select(static f => f.ObjectId)],
            files.Sum(static f => f.SizeBytes),
            files.Count(static f => f.Place == LibraryPlace.Direct || f.PlaceIsPrivate),
            files.Any(static f => f.Place == LibraryPlace.Customer),
            fromDetail);
        this.Changed?.Invoke();
    }

    // The files go from the grid as the server answers. What stays chosen is what can still be asked for: a file under a
    // hold and one that was not reached, not one the member's role forbids.
    private void OnSettled(IReadOnlyList<Guid> gone, IReadOnlyList<Guid> refused)
    {
        foreach (Guid file in refused)
        {
            this.Choice.Remove(file);
        }

        foreach (Guid file in gone)
        {
            _ = _gone.Add(file);
            this.Choice.Remove(file);
        }

        _ = _files.RemoveAll(f => _gone.Contains(f.ObjectId));
        this.Changed?.Invoke();
    }

    // Everything on the page went while more follows: the page would say that there is nothing.
    private async Task FillAsync(CancellationToken ct)
    {
        if (_files.Count == 0 && this.HasMore)
        {
            await this.LoadMoreAsync(true, ct).ConfigureAwait(false);
        }
    }

    // After the open file went, the one that took its place is shown, or the dialog closes at the end.
    private async Task AfterOpenFileAsync(LibraryDeletionRequest request, CancellationToken ct)
    {
        if (!request.FromDetail || this.Selected is not { } file || !_gone.Contains(file.ObjectId) || _openAt < 0)
        {
            return;
        }

        if (_openAt >= _files.Count && this.HasMore)
        {
            await this.LoadMoreAsync(true, ct).ConfigureAwait(false);
        }

        if (this.Selected?.ObjectId != file.ObjectId)
        {
            return;
        }

        if (_openAt >= _files.Count)
        {
            this.CloseDetail();
            return;
        }

        int asked = this.Select(_files[_openAt]);
        await this.ShowPictureAsync(asked, ct).ConfigureAwait(false);
    }
}
