// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

// Sending: one run at a time, one file after the other, each with its own link asked for just before it is sent.
public sealed partial class StaffFilesScreen
{
    private readonly List<StaffUpload> _uploads = [];
    private readonly Dictionary<Guid, string> _leftOld = [];
    private TaskCompletionSource? _connected;
    private int _run;

    /// <summary>Gets the chosen files that are not stored.</summary>
    public IReadOnlyList<StaffUpload> Uploads => _uploads;

    /// <summary>Gets a value indicating whether a run is on.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>
    /// Gets the replaced files that are still there although the new file is stored, each with the key of why. For these
    /// only the deletion is offered again.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> LeftOld => _leftOld;

    /// <summary>
    /// Takes the files chosen in <paramref name="inputId"/> and sends them. <paramref name="kindName"/> names a file whose
    /// own name leaves nothing; <paramref name="replaces"/> is deleted once the new file is stored.
    /// </summary>
    public async Task ChooseAsync(StaffFileKind kind, string inputId, string kindName, Guid replaces = default, CancellationToken ct = default)
    {
        int generation = _generation;
        IReadOnlyList<PickedFile> picked = await _transfer.TakeAsync(inputId, ct).ConfigureAwait(false);
        if (generation != _generation || this.IsRunning || !this.CanUpload || this.Files is not { } files)
        {
            await _transfer.DropAsync([.. picked.Select(static f => f.Key)], ct).ConfigureAwait(false);
            return;
        }

        int count = files.Count;
        List<string> refused = [];
        foreach (PickedFile file in picked)
        {
            string? type = StaffFileRules.TypeOf(file.Name, file.ContentType);
            string name = string.Empty;
            if (!StaffFileRules.IsIdCard(kind))
            {
                name = StaffFileRules.CleanName(file.Name);
                name = name.Length > 0 ? name : kindName;
            }

            StaffUpload upload = new(file.Key, file.Name, name, kind, type ?? string.Empty, file.Size, replaces)
            {
                ErrorKey = type is null ? "StaffFile_Error_Type"
                    : file.Size <= 0 ? "StaffFile_Error_Empty"
                    : file.Size > StaffFileLimits.MaxBytes ? "StaffFile_Error_TooLarge"
                    : count >= StaffFileLimits.MaxFilesPerRecord ? "StaffFile_Error_Count"
                    : null,
            };
            if (upload.ErrorKey is null)
            {
                count++;
            }
            else
            {
                upload.State = StaffUploadState.Failed;
                refused.Add(file.Key);
            }

            _uploads.Add(upload);
        }

        if (refused.Count > 0)
        {
            await _transfer.DropAsync(refused, ct).ConfigureAwait(false);
        }

        await this.RunAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether a failed file may be tried again. A store that takes no file is asked for no new upload; a file that was
    /// sent already may still be filed.
    /// </summary>
    public bool MayRetry(StaffUpload upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        return upload.CanRetry && this.CanManage && (upload.ObjectId != Guid.Empty || this.StoreEncrypts);
    }

    /// <summary>Sends a failed file again, without choosing it anew.</summary>
    public Task RetryAsync(StaffUpload upload, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (this.IsRunning || !this.MayRetry(upload) || !_uploads.Contains(upload))
        {
            return Task.CompletedTask;
        }

        upload.State = StaffUploadState.Waiting;
        upload.ErrorKey = null;
        upload.CanRetry = false;
        return this.RunAsync(ct);
    }

    /// <summary>Takes a failed file off the list.</summary>
    public async Task DismissAsync(StaffUpload upload, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (upload.State == StaffUploadState.Failed && _uploads.Remove(upload))
        {
            this.Changed?.Invoke();
            await _transfer.DropAsync([upload.Key], ct).ConfigureAwait(false);
        }
    }

    /// <summary>Cancels the file that is going up and those waiting. Not once the server was asked to file it.</summary>
    public void CancelRun()
    {
        if (this.IsRunning && _uploads.All(static u => u.State != StaffUploadState.Completing))
        {
            this.EndRun(static u => u.State != StaffUploadState.Failed);
        }
    }

    /// <summary>The connection came back, or went: a run that waits for it goes on.</summary>
    public void ConnectionChanged()
    {
        if (!_offline())
        {
            _ = _connected?.TrySetResult();
            _connected = null;
        }
    }

    /// <summary>Deletes a replaced file that is still there.</summary>
    public Task DeleteLeftOldAsync(Guid fileId, CancellationToken ct = default)
        => this.CanManage && _leftOld.ContainsKey(fileId) ? this.DeleteReplacedAsync(fileId, ct) : Task.CompletedTask;

    private void StopRun() => this.EndRun(static _ => true);

    private void EndRun(Func<StaffUpload, bool> drops)
    {
        _run++;
        bool ran = this.IsRunning;
        this.IsRunning = false;
        string[] keys = [.. _uploads.Where(drops).Select(static u => u.Key)];
        _ = _uploads.RemoveAll(u => drops(u));
        _ = _connected?.TrySetResult();
        _connected = null;
        if (ran)
        {
            _ = _transfer.StopAsync(TransferGroup.Upload);
        }

        if (keys.Length > 0)
        {
            _ = _transfer.DropAsync(keys);
        }

        this.Changed?.Invoke();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        int run = _run;
        this.IsRunning = true;
        this.Changed?.Invoke();
        try
        {
            while (run == _run && _uploads.FirstOrDefault(static u => u.State == StaffUploadState.Waiting) is { } next)
            {
                await this.SendAsync(next, run, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (run == _run)
            {
                this.IsRunning = false;
                this.Changed?.Invoke();
            }
        }
    }

    // Returns false once the run is over.
    private async Task<bool> ConnectedAsync(int run)
    {
        while (run == _run && (_offline() || _client() is null))
        {
            _connected ??= new TaskCompletionSource();
            await _connected.Task.ConfigureAwait(false);
        }

        return run == _run;
    }

    private async Task SendAsync(StaffUpload upload, int run, CancellationToken ct)
    {
        try
        {
            if (!await this.ConnectedAsync(run).ConfigureAwait(false) || _client() is not { } client)
            {
                return;
            }

            (Guid recordId, string? notMade) = await _record.EnsureStoredAsync(ct).ConfigureAwait(false);
            if (run != _run)
            {
                return;
            }

            if (notMade is not null)
            {
                this.Fail(upload, notMade);
                return;
            }

            _listOf = recordId;
            if (upload.ObjectId == Guid.Empty)
            {
                upload.State = StaffUploadState.Sending;
                upload.Percent = 0;
                this.Changed?.Invoke();
                StaffFileUpload link;
                try
                {
                    link = await client.RequestFileUploadAsync(recordId, upload.ContentType, upload.Size, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
                {
                    // A phone drops the connection while its camera is open: asking for a link again is harmless.
                    if (!await this.ConnectedAsync(run).ConfigureAwait(false) || _client() is not { } again)
                    {
                        return;
                    }

                    client = again;
                    link = await client.RequestFileUploadAsync(recordId, upload.ContentType, upload.Size, ct).ConfigureAwait(false);
                }

                if (run != _run)
                {
                    return;
                }

                if (link.Status != OpStatus.Ok)
                {
                    await this.RefuseAsync(upload, link.Status, run, ct).ConfigureAwait(false);
                    return;
                }

                TransferResult sent = await _transfer.UploadAsync(
                    upload.Key,
                    link.Url,
                    link.ContentType,
                    link.Headers,
                    percent =>
                    {
                        if (run == _run)
                        {
                            upload.Percent = percent;
                            this.Changed?.Invoke();
                        }
                    },
                    ct).ConfigureAwait(false);
                if (run != _run)
                {
                    return;
                }

                if (sent != TransferResult.Done)
                {
                    this.Fail(upload, sent == TransferResult.ForeignOrigin ? "StaffFile_Error_OtherServer" : "StaffFile_Error_Transfer", retry: true);
                    return;
                }

                upload.ObjectId = link.ObjectId;
            }

            await this.CompleteAsync(upload, recordId, run, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (run == _run)
            {
                this.Fail(upload, ScreenErrors.ForException(ex), retry: true);
            }
        }
    }

    private async Task CompleteAsync(StaffUpload upload, Guid recordId, int run, CancellationToken ct)
    {
        upload.State = StaffUploadState.Completing;
        this.Changed?.Invoke();
        if (_client() is not { } client)
        {
            this.Fail(upload, "StaffFile_Error_NotFiled", retry: true);
            return;
        }

        StaffFileEdit edit = new(upload.Kind, upload.Name, Guid.Empty, Guid.Empty);
        OpStatus status;
        try
        {
            try
            {
                (status, _) = await client.CompleteFileUploadAsync(recordId, upload.ObjectId, edit, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                // The answer is lost: only the answer to the same completion says whether the file is stored.
                if (!await this.ConnectedAsync(run).ConfigureAwait(false) || _client() is not { } again)
                {
                    return;
                }

                (status, _) = await again.CompleteFileUploadAsync(recordId, upload.ObjectId, edit, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (run == _run)
            {
                this.Fail(upload, "StaffFile_Error_NotFiled", retry: true);
            }

            return;
        }

        if (run != _run)
        {
            return;
        }

        if (status == OpStatus.Unavailable)
        {
            this.Fail(upload, "StaffFile_Error_NotFiled", retry: true);
        }
        else if (status != OpStatus.Ok)
        {
            // A new upload from here on.
            upload.ObjectId = Guid.Empty;
            if (status == OpStatus.NotFound)
            {
                this.Fail(upload, "StaffFile_Error_Expired", retry: true);
            }
            else
            {
                await this.RefuseAsync(upload, status, run, ct).ConfigureAwait(false);
            }
        }
        else
        {
            _ = _uploads.Remove(upload);
            await _transfer.DropAsync([upload.Key], ct).ConfigureAwait(false);
            if (upload.Replaces != Guid.Empty)
            {
                await this.DeleteReplacedAsync(upload.Replaces, ct).ConfigureAwait(false);
            }

            // The record's version does not tell that it can no longer be removed as a mistake.
            if (run == _run && StaffFileRules.EndsRemovalAsMistake(upload.Kind))
            {
                await _record.LoadAsync(recordId, ct).ConfigureAwait(false);
            }

            if (run == _run)
            {
                await this.LoadAsync(ct).ConfigureAwait(false);
            }
        }
    }

    // What the server refused to take, told apart by the list read after it where the answer alone does not.
    private async Task RefuseAsync(StaffUpload upload, OpStatus status, int run, CancellationToken ct)
    {
        if (status is OpStatus.Unavailable or OpStatus.Invalid)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
            if (run != _run)
            {
                return;
            }
        }

        string key = status == OpStatus.Unavailable ? (this.StoreEncrypts ? "StaffFile_Error_StoreAway" : "StaffFile_Error_NotTaking")
            : status == OpStatus.Invalid ? (this.Files?.Count >= StaffFileLimits.MaxFilesPerRecord ? "StaffFile_Error_Count" : "StaffFile_Error_Refused")
            : status == OpStatus.Conflict ? "StaffFile_Error_StorageFull"
            : status == OpStatus.NotFound ? "Staff_Error_SaveGone"
            : ScreenErrors.ForStatus(status);
        // A store that does not encrypt takes nothing, so sending again is not offered.
        bool notTaking = status == OpStatus.Unavailable && !this.StoreEncrypts;
        this.Fail(upload, key, retry: status != OpStatus.Invalid && !notTaking);
    }

    private void Fail(StaffUpload upload, string key, bool retry = false)
    {
        upload.State = StaffUploadState.Failed;
        upload.ErrorKey = key;
        upload.CanRetry = retry;
        this.Changed?.Invoke();
    }

    private async Task DeleteReplacedAsync(Guid fileId, CancellationToken ct)
    {
        int generation = _generation;
        int run = _run;
        if (_client() is not { } client)
        {
            _leftOld[fileId] = "StaffFile_Replace_Connection";
            this.Changed?.Invoke();
            return;
        }

        string? reason;
        try
        {
            OpStatus status = await client.DeleteFileAsync(fileId, ct).ConfigureAwait(false);
            reason = status is OpStatus.Ok or OpStatus.NotFound ? null
                : status == OpStatus.Conflict ? "StaffFile_Replace_Hold"
                : ScreenErrors.ForStatus(status);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            reason = "StaffFile_Replace_Connection";
            if (!await this.ConnectedAsync(run).ConfigureAwait(false))
            {
                return;
            }
        }

        if (generation != _generation)
        {
            return;
        }

        if (reason is null)
        {
            _ = _leftOld.Remove(fileId);
        }
        else
        {
            _leftOld[fileId] = reason;
        }

        // A file that is gone after all leaves the mark with the list.
        await this.LoadAsync(ct).ConfigureAwait(false);
    }
}
