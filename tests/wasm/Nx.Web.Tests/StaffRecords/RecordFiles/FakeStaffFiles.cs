// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

namespace Nx.Web.Tests.StaffRecords.RecordFiles;

/// <summary>The files as the server would keep them, with invented names. A test may replace any answer.</summary>
internal sealed class FakeStaffFiles
{
    private readonly Dictionary<Guid, (Guid Record, string Type, long Size)> _pending = [];

    public FakeStaffFiles(IStaffRecordSocketClient client)
    {
        _ = client.ListFilesAsync(default, default).ReturnsForAnyArgs(call =>
        {
            this.Listed++;
            Guid record = call.ArgAt<Guid>(0);
            return Task.FromResult((this.ListStatus, this.ListStatus == OpStatus.Ok
                ? new StaffFileList(this.StoreEncrypts, [.. this.Files.Where(f => this.RecordOf(f.FileId) == record)])
                : null));
        });
        _ = client.RequestFileUploadAsync(default, default!, default, default).ReturnsForAnyArgs(call =>
        {
            Guid objectId = Guid.CreateVersion7();
            _pending[objectId] = (call.ArgAt<Guid>(0), call.ArgAt<string>(1), call.ArgAt<long>(2));
            this.Requested.Add((call.ArgAt<string>(1), call.ArgAt<long>(2)));
            OpStatus status = this.RequestStatus;
            return Task.FromResult(new StaffFileUpload(
                status, status == OpStatus.Ok ? objectId : Guid.Empty, "https://store.example.com/put", call.ArgAt<string>(1),
                new Dictionary<string, string>(StringComparer.Ordinal)));
        });
        _ = client.CompleteFileUploadAsync(default, default, default!, default).ReturnsForAnyArgs(call =>
        {
            (Guid record, Guid objectId, StaffFileEdit edit) = (call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<StaffFileEdit>(2));
            this.Completed.Add((objectId, edit));
            if (this.LoseCompletions > 0)
            {
                this.LoseCompletions--;
                return Task.FromException<(OpStatus, Guid)>(new TimeoutException());
            }

            OpStatus status = this.CompleteStatus.Count > 0 ? this.CompleteStatus.Dequeue() : OpStatus.Ok;
            if (status != OpStatus.Ok)
            {
                return Task.FromResult((status, Guid.Empty));
            }

            // Sent again it answers with the same file.
            if (this.Files.All(f => f.FileId != objectId))
            {
                (_, string type, long size) = _pending[objectId];
                _ = this.Add(record, edit.Kind, edit.Name, type, size, objectId);
            }

            return Task.FromResult((OpStatus.Ok, objectId));
        });
        _ = client.DeleteFileAsync(default, default).ReturnsForAnyArgs(call =>
        {
            Guid id = call.ArgAt<Guid>(0);
            this.Deleted.Add(id);
            OpStatus status = this.DeleteStatus;
            if (status == OpStatus.Ok)
            {
                _ = this.Files.RemoveAll(f => f.FileId == id);
            }

            return Task.FromResult(status);
        });
        _ = client.ChangeFileAsync(default, default, default!, default).ReturnsForAnyArgs(call =>
        {
            (Guid id, long version, StaffFileEdit edit) = (call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffFileEdit>(2));
            this.Changed.Add(edit);
            if (this.ChangeStatus is { } refused)
            {
                return Task.FromResult(refused);
            }

            int at = this.Files.FindIndex(f => f.FileId == id);
            if (at < 0)
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            if (this.Files[at].Version != version)
            {
                return Task.FromResult(OpStatus.Stale);
            }

            this.Files[at] = this.Files[at] with
            {
                Kind = edit.Kind,
                Name = edit.Name,
                ContractRowId = edit.ContractRowId,
                EventRowId = edit.EventRowId,
                Version = version + 1,
            };
            return Task.FromResult(OpStatus.Ok);
        });
        _ = client.OpenFileAsync(default, default).ReturnsForAnyArgs(_ =>
        {
            this.Opened++;
            return Task.FromResult(new StaffFileLink(OpStatus.Ok, "https://store.example.com/view"));
        });
        _ = client.DownloadFileAsync(default, default).ReturnsForAnyArgs(_ =>
        {
            this.Downloaded++;
            return Task.FromResult(new StaffFileLink(OpStatus.Ok, "https://store.example.com/get"));
        });
    }

    public List<StaffFile> Files { get; } = [];

    private Dictionary<Guid, Guid> Records { get; } = [];

    public bool StoreEncrypts { get; set; } = true;

    public OpStatus ListStatus { get; set; } = OpStatus.Ok;

    public OpStatus RequestStatus { get; set; } = OpStatus.Ok;

    public Queue<OpStatus> CompleteStatus { get; } = new();

    /// <summary>Gets or sets how many completion answers are lost on the way back.</summary>
    public int LoseCompletions { get; set; }

    public OpStatus DeleteStatus { get; set; } = OpStatus.Ok;

    public OpStatus? ChangeStatus { get; set; }

    public List<(string Type, long Size)> Requested { get; } = [];

    public List<(Guid ObjectId, StaffFileEdit Edit)> Completed { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public List<StaffFileEdit> Changed { get; } = [];

    public int Listed { get; private set; }

    public int Opened { get; private set; }

    public int Downloaded { get; private set; }

    public StaffFile Add(Guid record, StaffFileKind kind, string name, string type = "image/png", long size = 2048, Guid id = default)
    {
        StaffFile file = new(
            id == Guid.Empty ? Guid.CreateVersion7() : id, kind, StaffFileRules.IsIdCard(kind) ? string.Empty : name, type, size,
            new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), "Người Thử", Guid.Empty, Guid.Empty, 1);
        this.Records[file.FileId] = record;
        this.Files.Insert(0, file);
        return file;
    }

    private Guid RecordOf(Guid fileId) => this.Records.GetValueOrDefault(fileId);
}

/// <summary>The script's side of a transfer, scripted by a test.</summary>
internal sealed class FakeFileTransfer : IFileTransfer
{
    private int _next = 1;

    /// <summary>Gets the files the next choice hands over.</summary>
    public List<(string Name, string Type, long Size)> Chosen { get; } = [];

    /// <summary>Gets the results of the uploads in turn; when empty an upload succeeds.</summary>
    public Queue<TransferResult> Results { get; } = new();

    /// <summary>Gets or sets what holds the next upload, show or save back until the test lets it go.</summary>
    public TaskCompletionSource<TransferResult>? Held { get; set; }

    public List<string> Sent { get; } = [];

    public List<string> Taken { get; } = [];

    public List<string> Dropped { get; } = [];

    public List<TransferGroup> Stopped { get; } = [];

    public List<string> Shown { get; } = [];

    public List<string> Cleared { get; } = [];

    public List<(string Name, string Type, string Fallback)> Saved { get; } = [];

    public int Released { get; private set; }

    public Action<int>? Progress { get; private set; }

    public Task<ChosenFile?> InspectAsync(string inputId, CancellationToken ct = default) => Task.FromResult<ChosenFile?>(null);

    public Task<IReadOnlyList<PickedFile>> TakeAsync(string inputId, CancellationToken ct = default)
    {
        List<PickedFile> picked = [.. this.Chosen.Select(f => new PickedFile("k" + _next++.ToString(CultureInfo.InvariantCulture), f.Name, f.Type, f.Size))];
        this.Taken.AddRange(picked.Select(static p => p.Key));
        return Task.FromResult<IReadOnlyList<PickedFile>>(picked);
    }

    public Task DropAsync(IReadOnlyList<string> keys, CancellationToken ct = default)
    {
        this.Dropped.AddRange(keys);
        return Task.CompletedTask;
    }

    public Task<TransferResult> UploadAsync(
        string source, string url, string contentType, IReadOnlyDictionary<string, string> headers, Action<int>? progress = null, CancellationToken ct = default)
    {
        this.Sent.Add(source);
        this.Progress = progress;
        if (this.Held is { } held)
        {
            return held.Task;
        }

        return Task.FromResult(this.Results.Count > 0 ? this.Results.Dequeue() : TransferResult.Done);
    }

    public Task<(TransferResult Result, string? DataUrl)> ReadImageAsync(string url, CancellationToken ct = default)
        => Task.FromResult<(TransferResult, string?)>((TransferResult.Failed, null));

    public Task<TransferResult> ShowAsync(string url, string elementId, long maxBytes, CancellationToken ct = default)
    {
        this.Shown.Add(url);
        return this.Held?.Task ?? Task.FromResult(this.Results.Count > 0 ? this.Results.Dequeue() : TransferResult.Done);
    }

    public Task ClearAsync(string elementId, CancellationToken ct = default)
    {
        this.Cleared.Add(elementId);
        return Task.CompletedTask;
    }

    public Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName, long maxBytes, CancellationToken ct = default)
    {
        this.Saved.Add((name, contentType, fallbackName));
        return this.Held?.Task ?? Task.FromResult(this.Results.Count > 0 ? this.Results.Dequeue() : TransferResult.Done);
    }

    public Task ReleaseAsync(CancellationToken ct = default)
    {
        this.Released++;
        return Task.CompletedTask;
    }

    public Task StopAsync(TransferGroup group = TransferGroup.All, CancellationToken ct = default)
    {
        this.Stopped.Add(group);
        return Task.CompletedTask;
    }
}
