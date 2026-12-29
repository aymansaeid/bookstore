using BookStore.Api.Controllers;
using BookStore.Domain.Books;
using BookStore.Infrastructure.Import;
using ClosedXML.Excel;
using FluentAssertions;

namespace BookStore.Api.Tests;

public class BookImportSpreadsheetTests
{
    private readonly ClosedXmlBookSpreadsheet _spreadsheet = new();

    [Fact]
    public void A_filled_template_reads_back_row_by_row()
    {
        var template = _spreadsheet.CreateTemplate(["الحديث", "الحديث › الشروح"]);

        using var workbook = new XLWorkbook(new MemoryStream(template));
        var sheet = workbook.Worksheet("الكتب");
        sheet.Cell(2, 1).SetValue("9789953520848");
        sheet.Cell(2, 2).SetValue("زاد المعاد");
        sheet.Cell(2, 4).SetValue("ابن القيم");
        sheet.Cell(2, 5).SetValue("شعيب الأرناؤوط، عبد القادر الأرناؤوط");
        sheet.Cell(2, 6).SetValue("الحديث › الشروح");
        sheet.Cell(2, 7).SetValue(450);
        sheet.Cell(2, 9).SetValue(12);
        sheet.Cell(2, 10).SetValue("مجلد");
        sheet.Cell(2, 11).SetValue(2400);
        sheet.Cell(2, 15).SetValue(new DateTime(2019, 5, 1));
        sheet.Cell(2, 19).SetValue("لا");
        // Row 3 left empty: skipped. Row 4: a long ISBN Excel stored as a number.
        sheet.Cell(4, 1).SetValue(9789953520855d);
        sheet.Cell(4, 7).SetValue("مئة");

        using var filled = new MemoryStream();
        workbook.SaveAs(filled);
        filled.Position = 0;

        var result = _spreadsheet.Read(filled);

        result.Rows.Should().HaveCount(2);
        var (first, firstErrors) = result.Rows[0];
        firstErrors.Should().BeEmpty();
        first.RowNumber.Should().Be(2);
        first.Isbn.Should().Be("9789953520848");
        first.Muhaqqiqs.Should().Equal("شعيب الأرناؤوط", "عبد القادر الأرناؤوط");
        first.Category.Should().Be("الحديث › الشروح");
        first.Price.Should().Be(450m);
        first.Format.Should().Be(BookFormat.Hardcover);
        first.PublicationYear.Should().Be(2019);
        first.Visible.Should().BeFalse();

        var (second, secondErrors) = result.Rows[1];
        second.RowNumber.Should().Be(4);
        second.Isbn.Should().Be("9789953520855");
        secondErrors.Should().ContainSingle(e => e.Contains("السعر"));
    }

    [Fact]
    public void A_file_that_is_not_a_workbook_is_reported_not_thrown()
    {
        var result = _spreadsheet.Read(new MemoryStream("PK not really"u8.ToArray()));

        result.Rows.Should().BeEmpty();
        result.Problems.Should().ContainSingle();
    }

    [Fact]
    public void A_sheet_without_the_header_row_is_reported()
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet("Sheet1").Cell(1, 1).SetValue("hello");
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        _spreadsheet.Read(stream).Problems.Should().ContainSingle(p => p.Contains("سطر العناوين"));
    }

    [Theory]
    [InlineData("9789953520848.jpg", "9789953520848", true)]
    [InlineData("978-9953-52084-8.JPG", "9789953520848", true)]
    [InlineData("9789953520848-2.jpg", "9789953520848", false)]
    [InlineData("9789953520848 (2).jpeg", "9789953520848", false)]
    [InlineData("9789953520848_back.png", "9789953520848", false)]
    [InlineData("٩٧٨٩٩٥٣٥٢٠٨٤٨.jpg", "9789953520848", true)]
    [InlineData("019852663X.webp", "019852663X", true)]
    public void Cover_file_names_carry_the_isbn(string name, string isbn, bool isCover) =>
        CoverFileName.Parse(name).Should().Be((isbn, isCover));

    [Theory]
    [InlineData("IMG_2041.jpg")]
    [InlineData("cover.jpg")]
    [InlineData("12345.jpg")]
    public void Names_without_an_isbn_are_refused(string name) =>
        CoverFileName.Parse(name).Should().BeNull();

    [Theory]
    [InlineData("9789953520848.jpg", null)]
    [InlineData("978-9953-52084-8.jpg", null)]
    [InlineData("9789953520848-2.jpg", 2)]
    [InlineData("9789953520848 (3).jpeg", 3)]
    [InlineData("9789953520848_back.png", null)]
    public void Photo_numbers_come_from_the_name(string name, int? number) =>
        CoverFileName.PhotoNumber(name).Should().Be(number);
}
