// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>Reads a file of customers and names the problem of each line. The rules repeat the server's; it decides.</summary>
public static class CustomerFileReader
{
    /// <summary>Most customer lines of one file.</summary>
    public const int MaxLines = 2000;

    /// <summary>Most bytes of one file.</summary>
    public const int MaxBytes = 1024 * 1024;

    private const int MaxName = CustomerImportLineWire.MaxDisplayName - WireBounds.TextSlack;
    private const int MaxPhone = CustomerImportLineWire.MaxPhoneNumber - WireBounds.TextSlack;
    private const int MaxEmail = CustomerImportLineWire.MaxEmail - WireBounds.TextSlack;

    private static readonly string[] s_nameHeaders = ["ten", "ten khach", "ten khach hang", "ho ten", "ho va ten", "name", "full name", "customer name"];
    private static readonly string[] s_phoneHeaders = ["so dien thoai", "dien thoai", "sdt", "phone", "phone number"];
    private static readonly string[] s_birthdayHeaders = ["ngay sinh", "sinh nhat", "birthday", "date of birth"];
    private static readonly string[] s_emailHeaders = ["email", "e-mail"];
    private static readonly string[] s_genderHeaders = ["gioi tinh", "gender"];
    private static readonly string[] s_birthdayFormats = ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-M-d"];

    /// <summary>Reads <paramref name="text"/>. Returns the key of what is wrong with the whole file, or null.</summary>
    public static string? Read(string text, out IReadOnlyList<CustomerFileLine> lines)
    {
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
        int[] at =
        [
            Array.FindIndex(header, static h => s_nameHeaders.Contains(h, StringComparer.Ordinal)),
            Array.FindIndex(header, static h => s_phoneHeaders.Contains(h, StringComparer.Ordinal)),
            Array.FindIndex(header, static h => s_birthdayHeaders.Contains(h, StringComparer.Ordinal)),
            Array.FindIndex(header, static h => s_emailHeaders.Contains(h, StringComparer.Ordinal)),
            Array.FindIndex(header, static h => s_genderHeaders.Contains(h, StringComparer.Ordinal)),
        ];
        if (at[0] < 0)
        {
            return "Book_Import_Header";
        }

        if (records.Count == 1)
        {
            return "Import_File_Empty";
        }

        if (records.Count - 1 > MaxLines)
        {
            return "Book_Import_TooManyLines";
        }

        Dictionary<string, int> numbers = new(StringComparer.Ordinal);
        List<CustomerFileLine> result = [];
        foreach (CsvRecord record in records.Skip(1))
        {
            string[] cells = [.. at.Select(i => i >= 0 && i < record.Cells.Count ? record.Cells[i].Trim() : string.Empty)];
            result.Add(ReadLine(record.Line, cells, numbers));
        }

        lines = result;
        return null;
    }

    /// <summary>
    /// A phone number as a file holds it: with spaces when it begins with 0, so that a spreadsheet keeps the 0.
    /// </summary>
    public static string PhoneCell(string phone)
    {
        ArgumentNullException.ThrowIfNull(phone);
        return phone.Length is >= 8 and <= 11 && phone[0] == '0' && phone.All(char.IsAsciiDigit)
            ? $"{phone[..4]} {phone[4..7]} {phone[7..]}"
            : phone;
    }

    private static CustomerFileLine ReadLine(int line, string[] cells, Dictionary<string, int> numbers)
    {
        string name = cells[0];

        // The portal puts an apostrophe before a cell that begins like a formula, a number with + among them.
        string phone = cells[1].StartsWith("'+", StringComparison.Ordinal) ? cells[1][1..] : cells[1];
        string email = cells[3];
        CustomerFileLine Problem(string key, string? argument = null) => new(line, cells, null, new ImportProblem(key, argument));

        if (name.Length == 0)
        {
            return Problem("Book_Import_NoName");
        }

        if (name.Length > MaxName)
        {
            return Problem("Import_Problem_NameTooLong");
        }

        string number = string.Empty;
        if (phone.Length > 0 && (phone.Length > MaxPhone || !TryNormalizePhone(phone, out number)))
        {
            return Problem("Book_Import_BadPhone");
        }

        if (!TryReadBirthday(cells[2], out byte day, out byte month, out short year))
        {
            return Problem("Book_Import_BadBirthday");
        }

        if (email.Length > MaxEmail)
        {
            return Problem("Import_Problem_EmailTooLong");
        }

        if (email.Length > 0 && !IsEmail(email))
        {
            return Problem("Import_Problem_BadEmail");
        }

        if (!TryReadGender(cells[4], out MemberGender gender))
        {
            return Problem("Book_Import_BadGender");
        }

        // The first line with a number is added; the later ones are named.
        if (number.Length > 0 && !numbers.TryAdd(number, line))
        {
            return Problem("Book_Import_NumberTwice", numbers[number].ToString(CultureInfo.InvariantCulture));
        }

        return new CustomerFileLine(line, cells, new NewCustomerDraft(name, phone, day, month, year, email, gender), null);
    }

    // A Vietnamese number beginning 0 or 84, or an international one beginning +.
    private static bool TryNormalizePhone(string input, out string phone)
    {
        phone = string.Empty;
        bool plus = input[0] == '+';
        string rest = plus ? input[1..] : input;
        if (!rest.All(static c => char.IsAsciiDigit(c) || c is ' ' or '.' or '-' or '(' or ')' or '\t'))
        {
            return false;
        }

        string digits = string.Concat(rest.Where(char.IsAsciiDigit));
        bool vietnam = digits.StartsWith("84", StringComparison.Ordinal);
        if (plus)
        {
            if (digits.Length is < 8 or > 15 || digits[0] == '0')
            {
                return false;
            }

            phone = vietnam && digits.Length == 11 && digits[2] is '3' or '5' or '7' or '8' or '9' ? "0" + digits[2..] : "+" + digits;
            return true;
        }

        if (digits.StartsWith('0'))
        {
            phone = digits;
            return digits.Length is 10 or 11;
        }

        if (vietnam && digits.Length is 11 or 12)
        {
            phone = "0" + digits[2..];
            return true;
        }

        return false;
    }

    // Empty, a day and a month, or with a year from 1900 to 2100.
    private static bool TryReadBirthday(string text, out byte day, out byte month, out short year)
    {
        day = 0;
        month = 0;
        year = 0;
        if (text.Length == 0)
        {
            return true;
        }

        // Without a year, 2000 stands in: it is a leap year, so it allows every day a month can have.
        bool whole = DateOnly.TryParseExact(text, s_birthdayFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date);
        if (!whole && !DateOnly.TryParseExact(
            text.Replace('-', '/').Replace('.', '/') + "/2000", "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return false;
        }

        if (whole && date.Year is < 1900 or > 2100)
        {
            return false;
        }

        day = (byte)date.Day;
        month = (byte)date.Month;
        year = whole ? (short)date.Year : (short)0;
        return true;
    }

    private static bool TryReadGender(string text, out MemberGender gender)
    {
        gender = VietnameseText.Fold(text) switch
        {
            "nam" or "male" => MemberGender.Male,
            "nu" or "female" => MemberGender.Female,
            "khac" or "other" => MemberGender.Other,
            _ => MemberGender.Unspecified,
        };
        return gender != MemberGender.Unspecified || text.Length == 0 || VietnameseText.Fold(text) == "chua ghi";
    }

    private static bool IsEmail(string email)
    {
        int at = email.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < email.Length - 1 && email.IndexOf('@', at + 1) < 0;
    }
}
