// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>Reads the accounts file and names every problem at its line. The rules repeat the server's; it decides.</summary>
public static class AccountFileReader
{
    /// <summary>Most account lines of one file: about three minutes of requests at the pace of <see cref="BulkRunner"/>.</summary>
    public const int MaxLines = 500;

    /// <summary>Most bytes of one file.</summary>
    public const int MaxBytes = 512 * 1024;

    private static readonly string[] s_nameHeaders = ["name", "full name", "display name", "ho ten", "ho va ten", "ten", "ten hien thi"];
    private static readonly string[] s_emailHeaders = ["email", "e-mail", "thu dien tu", "dia chi email"];
    private static readonly string[] s_roleHeaders = ["roles", "role", "vai tro"];

    /// <summary>Decodes UTF-8 with or without a byte order mark; false for any other encoding.</summary>
    public static bool TryDecode(byte[] bytes, out string text)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    /// <summary>Reads <paramref name="text"/>. Returns the key of what is wrong with the whole file, or null.</summary>
    /// <param name="text">The decoded file.</param>
    /// <param name="existingEmails">E-mails of the accounts the organization has.</param>
    /// <param name="roles">The role list; empty when the caller cannot read it.</param>
    /// <param name="mayGive">Whether the caller can give a role.</param>
    /// <param name="lines">The account lines.</param>
    /// <param name="shownName">The name the portal shows a role under, accepted beside its code and stored name.</param>
    public static string? Read(
        string text,
        IEnumerable<string> existingEmails,
        IReadOnlyList<OrganizationRoleDefinitionWire> roles,
        Func<string, bool> mayGive,
        out IReadOnlyList<AccountImportLine> lines,
        Func<OrganizationRoleDefinitionWire, string>? shownName = null)
    {
        ArgumentNullException.ThrowIfNull(existingEmails);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(mayGive);
        lines = [];
        if (!CsvText.TryRead(text, out IReadOnlyList<CsvRecord> records))
        {
            return "Import_File_Quote";
        }

        if (records.Count == 0)
        {
            return "Import_File_Empty";
        }

        string[] header = [.. records[0].Cells.Select(static c => VietnameseText.Fold(c.Trim()))];
        int nameAt = Array.FindIndex(header, static h => s_nameHeaders.Contains(h, StringComparer.Ordinal));
        int emailAt = Array.FindIndex(header, static h => s_emailHeaders.Contains(h, StringComparer.Ordinal));
        int rolesAt = Array.FindIndex(header, static h => s_roleHeaders.Contains(h, StringComparer.Ordinal));
        if (nameAt < 0 || emailAt < 0)
        {
            return "Import_File_Header";
        }

        if (records.Count == 1)
        {
            return "Import_File_Empty";
        }

        if (records.Count - 1 > MaxLines)
        {
            return "Import_File_TooManyLines";
        }

        HashSet<string> existing = new(existingEmails.Select(NormalizeEmail), StringComparer.Ordinal);
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        List<AccountImportLine> result = [];
        foreach (CsvRecord record in records.Skip(1))
        {
            string Cell(int at) => at >= 0 && at < record.Cells.Count ? record.Cells[at].Trim() : string.Empty;

            string name = Cell(nameAt);
            string email = Cell(emailAt);
            List<ImportProblem> problems = [];
            if (name.Length == 0)
            {
                problems.Add(new ImportProblem("Import_Problem_NoName"));
            }
            else if (name.Length > MemberProvisionDraft.MaxDisplayNameLength)
            {
                problems.Add(new ImportProblem("Import_Problem_NameTooLong"));
            }

            string normalized = NormalizeEmail(email);
            if (email.Length == 0)
            {
                problems.Add(new ImportProblem("Import_Problem_NoEmail"));
            }
            else if (normalized.Length > MemberProvisionDraft.MaxEmailLength)
            {
                problems.Add(new ImportProblem("Import_Problem_EmailTooLong"));
            }
            else if (!IsEmail(normalized))
            {
                problems.Add(new ImportProblem("Import_Problem_BadEmail"));
            }
            else if (seen.TryGetValue(normalized, out int first))
            {
                problems.Add(new ImportProblem("Import_Problem_Twice", first.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            else
            {
                seen[normalized] = record.Line;
                if (existing.Contains(normalized))
                {
                    problems.Add(new ImportProblem("Import_Problem_Exists"));
                }
            }

            List<string> slugs = [];
            foreach (string wanted in Cell(rolesAt).Split([',', ';', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                OrganizationRoleDefinitionWire? role = roles.FirstOrDefault(r => string.Equals(r.Slug, wanted, StringComparison.OrdinalIgnoreCase))
                    ?? roles.FirstOrDefault(r => string.Equals(VietnameseText.Fold(r.DisplayName), VietnameseText.Fold(wanted), StringComparison.Ordinal))
                    ?? roles.FirstOrDefault(r => shownName is not null && string.Equals(VietnameseText.Fold(shownName(r)), VietnameseText.Fold(wanted), StringComparison.Ordinal));
                if (role is null)
                {
                    problems.Add(new ImportProblem("Import_Problem_UnknownRole", wanted));
                }
                else if (!mayGive(role.Slug))
                {
                    problems.Add(new ImportProblem("Import_Problem_RoleForbidden", wanted));
                }
                else if (!slugs.Contains(role.Slug, StringComparer.Ordinal))
                {
                    slugs.Add(role.Slug);
                }
            }

            if (slugs.Count > MemberProvisionDraft.MaxRoleGrants)
            {
                problems.Add(new ImportProblem("Import_Problem_TooManyRoles"));
            }

            result.Add(new AccountImportLine(record.Line, name, email, slugs, problems));
        }

        lines = result;
        return null;
    }

    private static string NormalizeEmail(string email) => email.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant();

    private static bool IsEmail(string email)
    {
        int at = email.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < email.Length - 1 && email.IndexOf('@', at + 1) < 0 && !email.Any(char.IsWhiteSpace);
    }
}
