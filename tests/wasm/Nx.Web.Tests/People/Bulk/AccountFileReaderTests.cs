// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nx.Contracts.Identity.Roles;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Text;
using Xunit;

namespace Nx.Web.Tests.People.Bulk;

public sealed class AccountFileReaderTests
{
    private static readonly OrganizationRoleDefinitionWire[] s_roles =
    [
        new() { Slug = "member", DisplayName = "Member" },
        new() { Slug = "teacher", DisplayName = "Giáo viên" },
        new() { Slug = "owner", DisplayName = "Owner" },
    ];

    [Theory]
    [InlineData("name,email,roles\nAn,an@acme.vn,member")]
    [InlineData("\uFEFFHọ tên;Email;Vai trò\r\nAn;an@acme.vn;member\r\n")]
    [InlineData("\"Họ và tên\",\"Thư điện tử\",\"Vai trò\"\n\"An\",\"an@acme.vn\",\"member\"\n\n")]
    public void Read_EitherSeparatorAndLanguage(string text)
    {
        AccountImportLine line = Assert.Single(Read(text));

        Assert.Equal(("An", "an@acme.vn", 2), (line.Name, line.Email, line.Line));
        Assert.Equal(["member"], line.RoleSlugs);
        Assert.True(line.IsValid);
    }

    [Fact]
    public void Read_QuotedField_KeepsSeparatorsQuotesAndLineBreaks_AndLinesStayRight()
    {
        IReadOnlyList<AccountImportLine> lines = Read("name,email,roles\n\"Lê, \"\"An\"\"\nB\",an@acme.vn,\"Giáo viên; member\"\nC,c@acme.vn,teacher|member");

        Assert.Equal("Lê, \"An\"\nB", lines[0].Name);
        Assert.Equal(["teacher", "member"], lines[0].RoleSlugs);
        Assert.Equal((4, 2), (lines[1].Line, lines[1].RoleSlugs.Count));
    }

    [Theory]
    [InlineData(",a@acme.vn,", "Import_Problem_NoName")]
    [InlineData("An,,", "Import_Problem_NoEmail")]
    [InlineData("An,an.acme.vn,", "Import_Problem_BadEmail")]
    [InlineData("An,a n@acme.vn,", "Import_Problem_BadEmail")]
    [InlineData("An,HAVE@acme.vn,", "Import_Problem_Exists")]
    [InlineData("An,a@acme.vn,nobody", "Import_Problem_UnknownRole")]
    [InlineData("An,a@acme.vn,owner", "Import_Problem_RoleForbidden")]
    public void Read_ProblemIsNamedAtItsLine(string row, string key)
    {
        AccountImportLine line = Assert.Single(Read("name,email,roles\n" + row));

        Assert.Equal(key, Assert.Single(line.Problems).Key);
        Assert.Equal(2, line.Line);
    }

    [Fact]
    public void Read_TooLongAndTwice()
    {
        IReadOnlyList<AccountImportLine> lines = Read(
            "name,email\n" + new string('a', 81) + ",a@acme.vn\nB," + new string('b', 250) + "@acme.vn\nC,A@acme.vn");

        Assert.Equal("Import_Problem_NameTooLong", Assert.Single(lines[0].Problems).Key);
        Assert.Equal("Import_Problem_EmailTooLong", Assert.Single(lines[1].Problems).Key);
        Assert.Equal(new ImportProblem("Import_Problem_Twice", "2"), Assert.Single(lines[2].Problems));
    }

    [Theory]
    [InlineData("", "Import_File_Empty")]
    [InlineData("name,email\n", "Import_File_Empty")]
    [InlineData("ten dang nhap,email\nA,a@acme.vn", "Import_File_Header")]
    [InlineData("name,email\n\"A,a@acme.vn", "Import_File_Quote")]
    public void Read_WholeFileProblem(string text, string key)
        => Assert.Equal(key, AccountFileReader.Read(text, [], s_roles, static _ => true, out _));

    [Fact]
    public void Read_LineLimit()
    {
        static string File(int count) => "name,email\n" + string.Join('\n', Enumerable.Range(0, count).Select(static i => $"N{i},n{i}@acme.vn"));

        Assert.Null(AccountFileReader.Read(File(AccountFileReader.MaxLines), [], s_roles, static _ => true, out _));
        Assert.Equal("Import_File_TooManyLines", AccountFileReader.Read(File(AccountFileReader.MaxLines + 1), [], s_roles, static _ => true, out _));
    }

    [Fact]
    public void Decode_Utf8OnlyWithOrWithoutTheMark()
    {
        Assert.True(AccountFileReader.TryDecode([0xEF, 0xBB, 0xBF, (byte)'a'], out string marked));
        Assert.True(AccountFileReader.TryDecode(Encoding.UTF8.GetBytes("ệ"), out string plain));
        Assert.False(AccountFileReader.TryDecode([(byte)'a', 0xEA, (byte)'b'], out _));
        Assert.True(CsvText.TryRead(marked, out IReadOnlyList<CsvRecord> records));
        Assert.Equal("a", records[0].Cells[0]);
        Assert.Equal("ệ", plain);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+84")]
    [InlineData("-2")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tx")]
    [InlineData("  =cmd")]
    [InlineData("＝1")]
    public void Write_NoCellCanStartAFormula(string value)
    {
        Assert.Equal($"\"'{value}\"\r\n", CsvText.Write([[value]], ','));
        Assert.Equal("\"a\"\"b\";\"c\"\r\n", CsvText.Write([["a\"b", "c"]], ';'));
    }

    [Fact]
    public void Password_IsRandomLongAndSafeInASpreadsheet()
    {
        string[] passwords = [.. Enumerable.Range(0, 200).Select(static _ => InitialPassword.Create())];

        Assert.Equal(passwords.Length, passwords.Distinct(StringComparer.Ordinal).Count());
        Assert.All(passwords, static p =>
        {
            Assert.Equal(InitialPassword.Length, p.Length);
            Assert.All(p, static c => Assert.True(char.IsAsciiLetterOrDigit(c)));
        });
    }

    private static IReadOnlyList<AccountImportLine> Read(string text)
    {
        Assert.Null(AccountFileReader.Read(text, ["have@acme.vn"], s_roles, static slug => slug != "owner", out IReadOnlyList<AccountImportLine> lines));
        return lines;
    }

    [Fact]
    public void WriteForClipboard_NoCellHoldsATabOrALineBreak()
        => Assert.Equal(
            "\"An =1+1  x\"\t\"' =2\"\r\n",
            CsvText.WriteForClipboard([["An\t=1+1\r\nx", "\t=2"]]));
}
