// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// The zip of one personal-data export. It writes the entries, measures the archive after each of them and remembers
/// what each section holds, so that the manifest comes from what was written. Only one entry is open at a time.
/// </summary>
internal sealed class ExportArchive : IAsyncDisposable
{
    /// <summary>Maximum message objects per <c>messages-NNNN.json</c> file.</summary>
    internal const int MessagesPerFile = 5000;

    /// <summary>How many rows one page of a paged read holds; a shorter page is the last one.</summary>
    internal const int ReadBatch = 2000;

    private const int FlushThreshold = 64 * 1024;

    private readonly ZipArchive _zip;
#pragma warning disable CA2213 // The caller owns the destination; it is left open.
    private readonly Stream _destination;
#pragma warning restore CA2213
    private readonly long _maxBytes;
    private readonly bool _countsSingleFiles;
    private readonly List<Section> _sections = [];

    /// <summary>Starts an archive in <paramref name="destination"/> (seekable, left open).</summary>
    /// <param name="destination">Where the zip is written.</param>
    /// <param name="maxBytes">The size the archive may not exceed.</param>
    /// <param name="countsSingleFiles">Whether the manifest says <c>files</c> for a section that is always one file.</param>
    internal ExportArchive(Stream destination, long maxBytes, bool countsSingleFiles = false)
    {
        _destination = destination;
        _maxBytes = maxBytes;
        _countsSingleFiles = countsSingleFiles;
        _zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
    }

    private int? SingleFile => _countsSingleFiles ? 1 : null;

    /// <summary>Ends the zip; <see cref="CheckSize"/> measures it whole after this.</summary>
    public ValueTask DisposeAsync() => _zip.DisposeAsync();

    /// <exception cref="DataSubjectExportTooLargeException">The archive exceeded <paramref name="maxBytes"/>.</exception>
    internal static void CheckSize(Stream destination, long maxBytes)
    {
        if (destination.CanSeek && destination.Length > maxBytes)
        {
            throw new DataSubjectExportTooLargeException();
        }
    }

    internal static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    internal static void WriteNullableDate(Utf8JsonWriter w, string name, DateTimeOffset? value)
    {
        if (value is { } date)
        {
            w.WriteString(name, Iso(date));
        }
        else
        {
            w.WriteNull(name);
        }
    }

    internal static void WriteNullableGuid(Utf8JsonWriter w, string name, Guid? value)
    {
        if (value is { } id)
        {
            w.WriteString(name, id);
        }
        else
        {
            w.WriteNull(name);
        }
    }

    /// <summary>Writes a section that is one object; <paramref name="count"/> is 0 when the object is empty.</summary>
    internal async Task WriteObjectAsync(string file, string section, long count, Action<Utf8JsonWriter> write, CancellationToken ct)
    {
        await this.WriteEntryAsync(file, write, ct).ConfigureAwait(false);
        _sections.Add(new Section(section, count, this.SingleFile, null));
    }

    /// <summary>Writes a section that is one array of rows already read.</summary>
    internal async Task WriteListAsync<T>(
        string file,
        string section,
        IReadOnlyList<T> rows,
        Action<Utf8JsonWriter, T> write,
        string? note,
        CancellationToken ct)
    {
        ArrayEntry array = await ArrayEntry.OpenAsync(_zip, file, ct).ConfigureAwait(false);
        await using (array.ConfigureAwait(false))
        {
            for (int i = 0; i < rows.Count; i++)
            {
                array.Write(rows[i], write);
            }

            await array.CompleteAsync(ct).ConfigureAwait(false);
        }

        CheckSize(_destination, _maxBytes);
        _sections.Add(new Section(section, rows.Count, this.SingleFile, note));
    }

    /// <summary>
    /// Writes a section that is one array, read page by page so that no more than a page is held. With
    /// <paramref name="include"/> only the rows it accepts are written and counted.
    /// </summary>
    internal async Task WritePagedAsync<T, TCursor>(
        string file,
        string section,
        TCursor start,
        Func<TCursor, Task<IReadOnlyList<T>>> read,
        Func<T, TCursor> cursor,
        Func<T, bool>? include,
        Action<Utf8JsonWriter, T> write,
        CancellationToken ct)
    {
        long count = 0;
        ArrayEntry array = await ArrayEntry.OpenAsync(_zip, file, ct).ConfigureAwait(false);
        await using (array.ConfigureAwait(false))
        {
            TCursor after = start;
            while (true)
            {
                IReadOnlyList<T> batch = await read(after).ConfigureAwait(false);
                for (int i = 0; i < batch.Count; i++)
                {
                    if (include is null || include(batch[i]))
                    {
                        array.Write(batch[i], write);
                        count++;
                    }
                }

                await array.FlushAsync(ct).ConfigureAwait(false);
                CheckSize(_destination, _maxBytes);
                if (batch.Count < ReadBatch)
                {
                    break;
                }

                after = cursor(batch[^1]);
                ct.ThrowIfCancellationRequested();
            }

            await array.CompleteAsync(ct).ConfigureAwait(false);
        }

        CheckSize(_destination, _maxBytes);
        _sections.Add(new Section(section, count, this.SingleFile, null));
    }

    /// <summary>
    /// Writes a section read page by page into files <c>section-NNNN.json</c> of at most <see cref="MessagesPerFile"/>
    /// objects; there is one empty file when there is no row. Returns how many rows were written.
    /// </summary>
    internal async Task<long> WriteMessageFilesAsync<T, TCursor>(
        string section,
        TCursor start,
        Func<TCursor, Task<IReadOnlyList<T>>> read,
        Func<T, TCursor> cursor,
        Action<Utf8JsonWriter, T> write,
        CancellationToken ct)
    {
        long count = 0;
        int files = 0;
        int inFile = 0;
        ArrayEntry? array = null;
#pragma warning disable CA2000 // Disposed by CloseAsync, or by the finally block when the loop faults.
        try
        {
            TCursor after = start;
            while (true)
            {
                IReadOnlyList<T> batch = await read(after).ConfigureAwait(false);
                for (int i = 0; i < batch.Count; i++)
                {
                    if (array is null)
                    {
                        array = await ArrayEntry.OpenAsync(_zip, MessageFile(section, ++files), ct).ConfigureAwait(false);
                        inFile = 0;
                    }

                    array.Write(batch[i], write);
                    count++;
                    if (++inFile == MessagesPerFile)
                    {
                        await CloseAsync().ConfigureAwait(false);
                    }
                }

                if (batch.Count < ReadBatch)
                {
                    break;
                }

                after = cursor(batch[^1]);
                ct.ThrowIfCancellationRequested();
            }

            if (array is null && files == 0)
            {
                array = await ArrayEntry.OpenAsync(_zip, MessageFile(section, ++files), ct).ConfigureAwait(false);
            }

            if (array is not null)
            {
                await CloseAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (array is not null)
            {
                await array.DisposeAsync().ConfigureAwait(false);
            }
        }
#pragma warning restore CA2000

        _sections.Add(new Section(section, count, files, null));
        return count;

        async Task CloseAsync()
        {
            await array.CompleteAsync(ct).ConfigureAwait(false);
            await array.DisposeAsync().ConfigureAwait(false);
            array = null;
            CheckSize(_destination, _maxBytes);
        }
    }

    /// <summary>
    /// Writes <c>manifest.json</c>, the last entry: what <paramref name="writeSubject"/> says the export is about, and one
    /// row for each section written before, in the order written.
    /// </summary>
    internal Task WriteManifestAsync(
        Guid requestId,
        Action<Utf8JsonWriter> writeSubject,
        DateTimeOffset generatedAt,
        string? note,
        CancellationToken ct)
        => this.WriteEntryAsync(
            "manifest.json",
            w =>
            {
                w.WriteStartObject();
                w.WriteNumber("schemaVersion", 1);
                w.WriteString("requestId", requestId.ToString("N", CultureInfo.InvariantCulture));
                writeSubject(w);
                w.WriteString("generatedAt", Iso(generatedAt));
                if (note is not null)
                {
                    w.WriteString("note", note);
                }

                w.WriteStartObject("sections");
                foreach (Section section in _sections)
                {
                    w.WriteStartObject(section.Name);
                    w.WriteNumber("count", section.Count);
                    if (section.Files is { } files)
                    {
                        w.WriteNumber("files", files);
                    }

                    w.WriteBoolean("complete", true);
                    if (section.Note is not null)
                    {
                        w.WriteString("note", section.Note);
                    }

                    w.WriteEndObject();
                }

                w.WriteEndObject();
                w.WriteEndObject();
            },
            ct);

    private static string MessageFile(string section, int number)
        => string.Create(CultureInfo.InvariantCulture, $"{section}-{number:D4}.json");

    private async Task WriteEntryAsync(string file, Action<Utf8JsonWriter> write, CancellationToken ct)
    {
        ZipArchiveEntry entry = _zip.CreateEntry(file, CompressionLevel.Optimal);
        Stream stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            Utf8JsonWriter writer = new(stream);
            await using (writer.ConfigureAwait(false))
            {
                write(writer);
                await writer.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        CheckSize(_destination, _maxBytes);
    }

    private readonly record struct Section(string Name, long Count, int? Files, string? Note);

    // An entry that is one JSON array, open while its rows are written.
    private sealed class ArrayEntry : IAsyncDisposable
    {
        private readonly Stream _stream;
        private readonly Utf8JsonWriter _writer;

        private ArrayEntry(Stream stream)
        {
            _stream = stream;
            _writer = new Utf8JsonWriter(stream);
            _writer.WriteStartArray();
        }

        internal static async Task<ArrayEntry> OpenAsync(ZipArchive zip, string file, CancellationToken ct)
        {
            ZipArchiveEntry entry = zip.CreateEntry(file, CompressionLevel.Optimal);
            return new ArrayEntry(await entry.OpenAsync(ct).ConfigureAwait(false));
        }

        // The writer holds what it has not flushed, so a long list is handed to the archive as it grows and not built whole.
        internal void Write<T>(T row, Action<Utf8JsonWriter, T> write)
        {
            write(_writer, row);
            if (_writer.BytesPending >= FlushThreshold)
            {
                _writer.Flush();
            }
        }

        internal Task FlushAsync(CancellationToken ct) => _writer.FlushAsync(ct);

        internal Task CompleteAsync(CancellationToken ct)
        {
            _writer.WriteEndArray();
            return _writer.FlushAsync(ct);
        }

        public async ValueTask DisposeAsync()
        {
            await _writer.DisposeAsync().ConfigureAwait(false);
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
    }
}
