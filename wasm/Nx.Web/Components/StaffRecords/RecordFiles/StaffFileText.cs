// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Localization;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.StaffRecords;

namespace Nx.Web.Components.StaffRecords.RecordFiles;

/// <summary>What the files tab and its dialogs say about a file.</summary>
internal static class StaffFileText
{
    /// <summary>The name of a kind, as the slot is headed.</summary>
    public static string Kind(IStringLocalizer<Strings> texts, StaffFileKind kind)
        => texts[kind switch
        {
            StaffFileKind.Contract => "StaffFile_Kind_Contract",
            StaffFileKind.IdCardFront => "StaffFile_Kind_IdFront",
            StaffFileKind.IdCardBack => "StaffFile_Kind_IdBack",
            StaffFileKind.Degree => "StaffFile_Kind_Degree",
            StaffFileKind.Cv => "StaffFile_Kind_Cv",
            StaffFileKind.Decision => "StaffFile_Kind_Decision",
            StaffFileKind.HealthCertificate => "StaffFile_Kind_Health",
            StaffFileKind.Other or StaffFileKind.NotGiven or _ => "StaffFile_Kind_Other",
        }].Value;

    /// <summary>The day a file was added, on this device's calendar.</summary>
    public static string Added(StaffFile file)
        => DateTimeOffset.FromUnixTimeMilliseconds(file.CreatedAtUnixMs).LocalDateTime.ToString("d", CultureInfo.CurrentCulture);

    /// <summary>A short word for the accepted types.</summary>
    public static string Type(string contentType)
        => contentType switch
        {
            "application/pdf" => "PDF",
            "image/jpeg" => "JPG",
            "image/png" => "PNG",
            "image/webp" => "WebP",
            _ => "Word",
        };

    /// <summary>The size in KB or MB.</summary>
    public static string Size(long bytes)
        => bytes < 1024 * 1024
            ? Math.Max(1, (long)Math.Round(bytes / 1024d)).ToString(CultureInfo.CurrentCulture) + " KB"
            : (bytes / (1024d * 1024d)).ToString("0.#", CultureInfo.CurrentCulture) + " MB";

    /// <summary>The contract or event a file belongs to, or an empty text.</summary>
    public static string Row(IStringLocalizer<Strings> texts, StaffRecordSnapshot record, Guid contractRowId, Guid eventRowId)
    {
        if (record.Contracts.FirstOrDefault(r => r.RowId == contractRowId) is { } contract)
        {
            return Contract(texts, contract);
        }

        return record.Events.FirstOrDefault(r => r.RowId == eventRowId) is { } happened ? Event(texts, happened) : string.Empty;
    }

    /// <summary>A contract row as a choice.</summary>
    public static string Contract(IStringLocalizer<Strings> texts, StaffContract row)
        => string.Join(' ', new[]
        {
            texts[row.ContractRowId == Guid.Empty ? "Staff_Contract" : "Staff_Annex"].Value,
            row.Number.Length > 0 ? row.Number : StaffDates.Show(row.SigningDate),
        });

    /// <summary>An event as a choice.</summary>
    public static string Event(IStringLocalizer<Strings> texts, StaffEvent row)
        => string.Join(' ', new[]
        {
            texts[row.Kind switch
            {
                StaffEventKind.Training => "Staff_EventKind_Training",
                StaffEventKind.Discipline => "Staff_EventKind_Discipline",
                StaffEventKind.Accident => "Staff_EventKind_Accident",
                StaffEventKind.OccupationalDisease => "Staff_EventKind_OccupationalDisease",
                StaffEventKind.NotGiven or _ => "Staff_Event",
            }].Value,
            StaffDates.Show(row.Date),
        });
}
