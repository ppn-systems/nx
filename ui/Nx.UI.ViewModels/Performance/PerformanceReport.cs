// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Nx.UI.ViewModels.Performance;

/// <summary>What the report says about the device, apart from the numbers.</summary>
/// <param name="App">The version of the app.</param>
/// <param name="Device">Maker and model of a phone, or <see langword="null"/> on a computer: its name can hold a person's.</param>
/// <param name="Os">The operating system.</param>
/// <param name="Cores">The number of processor cores.</param>
public sealed record PerformanceDevice(string App, string? Device, string Os, int Cores);

/// <summary>
/// The text a member copies: one <c>key=value</c> per line, with the keys of <see cref="Keys"/>, the same in every
/// language. A list or room that counted nothing has its count line and no times.
/// </summary>
public static class PerformanceReport
{
    private static readonly string[] s_listNames = ["chats", "messages", "contacts", "customers"];
    private static readonly string[] s_roomNames = ["room", "room_waited"];

    /// <summary>Every key a report can hold, in the order of its lines.</summary>
    public static ReadOnlyCollection<string> Keys { get; } = BuildKeys().AsReadOnly();

    /// <summary>The report of <paramref name="recorder"/>.</summary>
    public static string Write(PerformanceRecorder recorder, TimeSpan duration, PerformanceDevice device)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        ArgumentNullException.ThrowIfNull(device);

        // In the order of the keys.
        List<string?> values =
        [
            OneLine(device.App),
            device.Device is { } name ? OneLine(name) : null,
            OneLine(device.Os),
            Number(device.Cores),
            Number((long)duration.TotalSeconds),
        ];
        for (int i = 0; i < s_listNames.Length; i++)
        {
            DurationStatistics list = recorder.List((PerformanceList)i);
            values.Add(Number(list.Count));
            values.Add(Time(list, list.Percentile(50)));
            values.Add(Time(list, list.Percentile(95)));
            values.Add(Time(list, list.Percentile(99)));
            values.Add(Time(list, list.Worst.TotalMilliseconds));
            values.Add(Number(list.Over25));
            values.Add(Number(list.Over50));
            values.Add(Number(list.Over100));
            values.Add(Number(list.Over700));
        }

        values.Add(Milliseconds(recorder.Other.Worst.TotalMilliseconds));
        values.Add(Number(recorder.Other.Over50));
        values.Add(Number(recorder.Other.Over100));
        values.Add(Number(recorder.Other.Over700));
        foreach (DurationStatistics room in (ReadOnlySpan<DurationStatistics>)[recorder.Room, recorder.RoomWaited])
        {
            values.Add(Number(room.Count));
            values.Add(Time(room, room.Percentile(50)));
            values.Add(Time(room, room.Worst.TotalMilliseconds));
        }

        StringBuilder text = new();
        for (int i = 0; i < Keys.Count; i++)
        {
            if (values[i] is { } value)
            {
                _ = text.Append(Keys[i]).Append('=').Append(value).Append('\n');
            }
        }

        return text.ToString();
    }

    private static List<string> BuildKeys()
    {
        List<string> keys = ["app", "device", "os", "cores", "seconds"];
        foreach (string list in s_listNames)
        {
            keys.AddRange(
            [
                list + ".frames", list + ".median_ms", list + ".p95_ms", list + ".p99_ms", list + ".worst_ms",
                list + ".over_25ms", list + ".over_50ms", list + ".over_100ms", list + ".over_700ms",
            ]);
        }

        keys.AddRange(["other.worst_ms", "other.over_50ms", "other.over_100ms", "other.over_700ms"]);
        foreach (string room in s_roomNames)
        {
            keys.AddRange([room + ".count", room + ".median_ms", room + ".worst_ms"]);
        }

        return keys;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Milliseconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // Nothing counted has no time: a 0 would read as fast.
    private static string? Time(DurationStatistics sample, double milliseconds)
        => sample.Count == 0 ? null : Milliseconds(milliseconds);

    private static string OneLine(string value) => value.ReplaceLineEndings(" ");
}
