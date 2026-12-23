// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Nx.Web.ViewModels.Text;

/// <summary>One record of a CSV text and the line of the file it starts on (the first line is 1).</summary>
public sealed record CsvRecord(int Line, IReadOnlyList<string> Cells);

/// <summary>Reads comma or semicolon CSV and writes text a spreadsheet opens without running anything.</summary>
public static class CsvText
{
    /// <summary>
    /// Splits <paramref name="text"/> into records. The separator is the one the header line has more of; a quoted field
    /// may hold separators, line breaks and doubled quotes. Empty lines are dropped, a leading byte order mark too.
    /// </summary>
    /// <returns>False when a quoted field is never closed.</returns>
    public static bool TryRead(string text, out IReadOnlyList<CsvRecord> records)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        char separator = SeparatorOf(text);
        List<CsvRecord> result = [];
        List<string> cells = [];
        StringBuilder cell = new();
        bool quoted = false;
        int line = 1;
        int start = 1;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    _ = cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    line += c == '\n' ? 1 : 0;
                    _ = cell.Append(c);
                }
            }
            else if (c == '"' && string.IsNullOrWhiteSpace(cell.ToString()))
            {
                _ = cell.Clear();
                quoted = true;
            }
            else if (c == separator)
            {
                cells.Add(cell.ToString());
                _ = cell.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                End();
                start = ++line;
            }
            else
            {
                _ = cell.Append(c);
            }
        }

        End();
        records = result;
        return !quoted;

        void End()
        {
            cells.Add(cell.ToString());
            _ = cell.Clear();
            if (cells.Any(static v => !string.IsNullOrWhiteSpace(v)))
            {
                result.Add(new CsvRecord(start, [.. cells]));
            }

            cells.Clear();
        }
    }

    /// <summary>
    /// Writes rows with every cell quoted and no cell able to start a formula: one that begins like a formula gets a
    /// leading apostrophe.
    /// </summary>
    public static string Write(IEnumerable<IReadOnlyList<string>> rows, char separator)
    {
        ArgumentNullException.ThrowIfNull(rows);
        StringBuilder text = new();
        foreach (IReadOnlyList<string> row in rows)
        {
            _ = text.AppendJoin(separator, row.Select(Quote)).Append("\r\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// The rows as tab-separated text for the clipboard. A tab or line break inside a cell becomes a space, so a paste
    /// target that ignores quotes cannot start a new cell there.
    /// </summary>
    public static string WriteForClipboard(IEnumerable<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Write(
            rows.Select(static row => (IReadOnlyList<string>)[.. row.Select(static v => v.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))]),
            '\t');
    }

    private static string Quote(string value)
    {
        // Leading spaces do not stop a spreadsheet from reading a formula behind them.
        string start = value.TrimStart(' ');
        bool formula = start.Length > 0 && start[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' or '＝' or '＋' or '－' or '＠';
        return "\"" + (formula ? "'" : string.Empty) + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static char SeparatorOf(string text)
    {
        int commas = 0;
        int semicolons = 0;
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && c is '\r' or '\n' && commas + semicolons > 0)
            {
                break;
            }
            else if (!quoted)
            {
                commas += c == ',' ? 1 : 0;
                semicolons += c == ';' ? 1 : 0;
            }
        }

        return semicolons > commas ? ';' : ',';
    }
}
