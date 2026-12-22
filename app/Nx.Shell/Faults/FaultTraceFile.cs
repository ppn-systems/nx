// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Nx.Shell.Faults;

/// <summary>
/// Bounded on-device trace of unhandled exceptions: exception types and stack frames only. Messages and exception data
/// are never written, because they can hold message text, names or phone numbers. Nothing is sent anywhere.
/// </summary>
public sealed class FaultTraceFile
{
    /// <summary>Largest size of the current file, and of the one previous file kept beside it.</summary>
    public const int MaxFileBytes = 32 * 1024;

    private const int MaxEntryChars = 8 * 1024;
    private const int MaxDepth = 5;

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    /// <summary>Initializes a new <see cref="FaultTraceFile"/> writing to <paramref name="path"/>.</summary>
    public FaultTraceFile(string path, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The file that keeps the older entries once the current one is full.</summary>
    public string PreviousPath => _path + ".previous";

    /// <summary>Appends <paramref name="exception"/>; a trace that cannot be written is dropped.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Recording a fault must never raise a second one inside an exception handler.")]
    public void Record(string source, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        try
        {
            StringBuilder entry = new();
            _ = entry.Append(CultureInfo.InvariantCulture, $"{_time.GetUtcNow():O} {source}\n");
            Describe(entry, exception, 0);
            if (entry.Length > MaxEntryChars)
            {
                entry.Length = MaxEntryChars;
                _ = entry.Append('\n');
            }

            byte[] bytes = Encoding.UTF8.GetBytes(entry.ToString());
            lock (_gate)
            {
                _ = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                FileInfo current = new(_path);
                if (current.Exists && current.Length + bytes.Length > MaxFileBytes)
                {
                    File.Move(_path, this.PreviousPath, overwrite: true);
                }

                using FileStream stream = new(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(bytes, 0, Math.Min(bytes.Length, MaxFileBytes));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nothing to do: the disk may be full or read-only.
        }
    }

    private static void Describe(StringBuilder entry, Exception exception, int depth)
    {
        _ = entry.Append(exception.GetType().FullName).Append('\n').Append(exception.StackTrace).Append('\n');
        if (depth >= MaxDepth || entry.Length >= MaxEntryChars)
        {
            return;
        }

        if (exception is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                _ = entry.Append("caused by ");
                Describe(entry, inner, depth + 1);
                if (entry.Length >= MaxEntryChars)
                {
                    return;
                }
            }
        }
        else if (exception.InnerException is { } cause)
        {
            _ = entry.Append("caused by ");
            Describe(entry, cause, depth + 1);
        }
    }
}
