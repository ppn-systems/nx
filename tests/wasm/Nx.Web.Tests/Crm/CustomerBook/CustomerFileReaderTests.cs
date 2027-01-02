// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

public sealed class CustomerFileReaderTests
{
    [Fact]
    public void Read_FindsTheColumnsByTheirHeads_InAnyOrderAndEitherLanguage()
    {
        IReadOnlyList<CustomerFileLine> vietnamese = Lines("Giới tính,Email,Ngày sinh,Số điện thoại,Tên\nNữ,a@b.vn,05/03/1990,0900 000 001,An");
        IReadOnlyList<CustomerFileLine> english = Lines("name,phone,birthday,email,gender\nAn,0900000001,5/3/1990,a@b.vn,female");

        NewCustomerDraft expected = new("An", "0900 000 001", 5, 3, 1990, "a@b.vn", MemberGender.Female);
        Assert.Equal(expected, Assert.Single(vietnamese).Customer);
        Assert.Equal(expected with { PhoneNumber = "0900000001" }, Assert.Single(english).Customer);
    }

    [Fact]
    public void Read_NeedsOnlyTheName()
    {
        Assert.Equal(new NewCustomerDraft("An", "", 0, 0, 0, "", MemberGender.Unspecified), Assert.Single(Lines("Tên\nAn")).Customer);
        Assert.Equal("Book_Import_Header", CustomerFileReader.Read("Số điện thoại\n0900000001", out _));
    }

    [Theory]
    [InlineData(",0900000001,,,", "Book_Import_NoName")]
    [InlineData("An,12345,,,", "Book_Import_BadPhone")]
    [InlineData("An,abc,,,", "Book_Import_BadPhone")]
    [InlineData("An,,31/02,,", "Book_Import_BadBirthday")]
    [InlineData("An,,05/03/1800,,", "Book_Import_BadBirthday")]
    [InlineData("An,,1990,,", "Book_Import_BadBirthday")]
    [InlineData("An,,,an,", "Import_Problem_BadEmail")]
    [InlineData("An,,,,x", "Book_Import_BadGender")]
    public void Read_NamesTheProblemOfALine_AndSendsNothingOfIt(string row, string key)
    {
        CustomerFileLine line = Assert.Single(Lines("name,phone,birthday,email,gender\n" + row));

        Assert.Equal(key, line.Problem?.Key);
        Assert.Null(line.Customer);
        Assert.Equal(CustomerFileLineState.Invalid, line.State);
    }

    [Fact]
    public void Read_HoldsTheNameAndTheEmailToTheServersLengths()
    {
        Assert.NotNull(Assert.Single(Lines("name\n" + new string('a', 100))).Customer);
        Assert.Equal("Import_Problem_NameTooLong", Assert.Single(Lines("name\n" + new string('a', 101))).Problem?.Key);
        Assert.Equal("Import_Problem_EmailTooLong", Assert.Single(Lines("name,email\nAn,a@" + new string('b', 253))).Problem?.Key);
    }

    [Fact]
    public void Read_NamesANumberTwiceInTheFile_HoweverItIsWritten()
    {
        IReadOnlyList<CustomerFileLine> lines = Lines("name,phone\nAn,0900000001\nBinh,+84 900 000 001\nChi,");

        Assert.NotNull(lines[0].Customer);
        Assert.Equal(new ImportProblem("Book_Import_NumberTwice", "2"), lines[1].Problem);
        Assert.NotNull(lines[2].Customer);
    }

    [Fact]
    public void Read_TakesABirthdayWithoutAYear()
    {
        NewCustomerDraft? customer = Assert.Single(Lines("name,birthday\nAn,29/02")).Customer;

        Assert.Equal((29, 2, 0), (customer!.BirthDay, customer.BirthMonth, customer.BirthYear));
    }

    [Theory]
    [InlineData("0900000001")]
    [InlineData("09000000012")]
    [InlineData("090000001")]
    [InlineData("84900000001")]
    [InlineData("8490000001")]
    [InlineData("+84900000001")]
    [InlineData("+12025550100")]
    [InlineData("+0900000001")]
    [InlineData("+1234567")]
    [InlineData("(090) 000.00-01")]
    [InlineData("900000001")]
    [InlineData("0900a00001")]
    [InlineData("09+00000001")]
    public void Read_TakesTheNumbersTheServerTakes(string phone)
    {
        bool server = VietnamesePhoneDetector.TryNormalize(phone, out _);

        Assert.Equal(server, Assert.Single(Lines("name,phone\nAn," + phone)).Customer is not null);
    }

    [Theory]
    [InlineData(29, 2, 0)]
    [InlineData(29, 2, 2001)]
    [InlineData(31, 4, 0)]
    [InlineData(1, 13, 2000)]
    [InlineData(1, 1, 1899)]
    [InlineData(1, 1, 2101)]
    [InlineData(1, 1, 1900)]
    public void Read_TakesTheBirthdaysTheServerTakes(byte day, byte month, short year)
    {
        string text = year == 0 ? $"{day}/{month}" : $"{day}/{month}/{year}";

        Assert.Equal(CustomerBookRules.IsValidBirthday(day, month, year), Assert.Single(Lines("name,birthday\nAn," + text)).Customer is not null);
    }

    [Fact]
    public void Read_HoldsAFileToTwoThousandLines()
    {
        Assert.Null(CustomerFileReader.Read("name\n" + string.Join('\n', Enumerable.Repeat("An", 2000)), out _));
        Assert.Equal("Book_Import_TooManyLines", CustomerFileReader.Read("name\n" + string.Join('\n', Enumerable.Repeat("An", 2001)), out _));
    }

    [Fact]
    public void PhoneCell_KeepsTheFirstZeroInASpreadsheet_AndReadsBack()
    {
        Assert.Equal("0900 000 001", CustomerFileReader.PhoneCell("0900000001"));
        Assert.Equal("+12025550100", CustomerFileReader.PhoneCell("+12025550100"));

        // The writer puts an apostrophe before a + and the reader takes it off.
        Assert.NotNull(Assert.Single(Lines("name,phone\nAn,'+12025550100")).Customer);
    }

    private static IReadOnlyList<CustomerFileLine> Lines(string file)
    {
        Assert.Null(CustomerFileReader.Read(file, out IReadOnlyList<CustomerFileLine> lines));
        return lines;
    }
}
