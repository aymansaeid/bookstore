using BookStore.Application.Books.Import;
using BookStore.Domain.Books;
using BookStore.Domain.Catalog;
using BookStore.Domain.Common;
using FluentAssertions;

namespace BookStore.Application.Tests.Import;

public class BookImportPlannerTests
{
    private static readonly CategoryIndex Categories = CategoryIndex.Build([
        WithId(Category.Create("الحديث", Slug.Create("hadith"), null, null, null, 0), 1),
        WithId(Category.Create("الشروح", Slug.Create("hadith-shuruh"), null, null, 1, 0), 2),
        WithId(Category.Create("الفقه", Slug.Create("fiqh"), null, null, null, 1), 3),
        WithId(Category.Create("الشروح", Slug.Create("fiqh-shuruh"), null, null, 3, 0), 4)
    ]);

    private static readonly MuhaqqiqIndex Muhaqqiqs = MuhaqqiqIndex.Build([
        WithId(Muhaqqiq.Create("شعيب الأرناؤوط", Slug.Create("arnaout"), null, [], false, 0), 7)
    ]);

    private static T WithId<T>(T entity, int id) where T : class
    {
        var type = entity.GetType();
        while (type.GetProperty("Id") is not { CanWrite: true } && type.BaseType is not null)
            type = type.BaseType;
        type.GetProperty("Id")!.SetValue(entity, id);
        return entity;
    }

    private static BookImportRow NewRow() => new()
    {
        RowNumber = 2,
        Isbn = "978-9953-52084-8",
        Title = "زاد المعاد",
        Author = "ابن قيم الجوزية",
        Price = 450m,
        Stock = 12,
        PageCount = 2400,
        Category = "الحديث › الشروح"
    };

    private static Book ExistingBook(int stock = 10, int reserved = 0)
    {
        var book = Book.Create("زاد المعاد", null, "ابن قيم الجوزية", Slug.Create("zad"), "9789953520848", "وصف",
            BookFormat.Hardcover, 2400, "ar", "الرسالة", new DateOnly(2019, 1, 1),
            BookDimensions.Create(800, 240, 170, 40), Money.From(450m, "TRY"), stock);
        WithId(book, 42);
        book.SetTaxonomy(2, []);
        if (reserved > 0)
            typeof(Book).GetProperty(nameof(Book.ReservedQuantity))!.SetValue(book, reserved);
        return book;
    }

    [Fact]
    public void A_complete_new_row_is_new()
    {
        var plan = BookImportPlanner.Plan(NewRow(), [], null, Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.New);
        plan.Errors.Should().BeEmpty();
        plan.CategoryId.Should().Be(2);
    }

    [Fact]
    public void A_new_row_without_required_fields_lists_each_one()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { Title = null, Price = null, PageCount = null }, [], null,
            Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Error);
        plan.Errors.Should().HaveCount(3);
    }

    [Fact]
    public void A_category_name_used_twice_must_name_its_parent()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { Category = "الشروح" }, [], null, Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Error);
        plan.Errors.Should().ContainSingle(e => e.Contains("أكثر من قسم"));
    }

    [Fact]
    public void An_unknown_category_is_an_error()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { Category = "التفسير" }, [], null, Categories, Muhaqqiqs);

        plan.Errors.Should().ContainSingle(e => e.Contains("غير موجود"));
    }

    [Fact]
    public void Muhaqqiqs_match_ignoring_hamza_and_new_names_are_kept_for_creation()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { Muhaqqiqs = ["شعيب الارناووط", "عبد القادر الأرناؤوط"] }, [],
            null, Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.New);
        plan.Muhaqqiqs!.Select(m => m.Id).Should().Equal(7, null);
        plan.Muhaqqiqs![1].Name.Should().Be("عبد القادر الأرناؤوط");
    }

    [Fact]
    public void The_same_values_again_change_nothing()
    {
        var row = new BookImportRow { RowNumber = 2, Isbn = "9789953520848", Price = 450m, Stock = 10 };

        var plan = BookImportPlanner.Plan(row, [], ExistingBook(), Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Unchanged);
    }

    [Fact]
    public void Empty_cells_keep_the_current_values_on_update()
    {
        var row = new BookImportRow { RowNumber = 2, Isbn = "9789953520848", Price = 500m };

        var plan = BookImportPlanner.Plan(row, [], ExistingBook(), Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Update);
        plan.Changes.Should().ContainSingle();
        plan.CategoryId.Should().Be(2, "an empty category cell keeps the book's section");
    }

    [Fact]
    public void Stock_cannot_drop_below_copies_held_by_unpaid_orders()
    {
        var row = new BookImportRow { RowNumber = 2, Isbn = "9789953520848", Stock = 1 };

        var plan = BookImportPlanner.Plan(row, [], ExistingBook(stock: 10, reserved: 3), Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Error);
    }

    [Fact]
    public void Compare_at_price_must_be_above_the_price()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { CompareAtPrice = 400m }, [], null, Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Error);
    }

    [Fact]
    public void Raising_the_price_past_the_old_discount_drops_the_discount_with_a_warning()
    {
        var book = ExistingBook();
        book.SetMerchandising(null, null, 500m, false, [], BookBadges.None, null);
        var row = new BookImportRow { RowNumber = 2, Isbn = "9789953520848", Price = 520m };

        var plan = BookImportPlanner.Plan(row, [], book, Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Update);
        plan.DropOldCompareAtPrice.Should().BeTrue();
        plan.Warnings.Should().NotBeEmpty();
    }

    [Fact]
    public void Cell_errors_from_the_file_make_the_row_an_error()
    {
        var plan = BookImportPlanner.Plan(NewRow() with { Price = null }, ["«السعر»: «abc» ليس رقماً."], null,
            Categories, Muhaqqiqs);

        plan.Status.Should().Be(BookImportStatus.Error);
        plan.Errors.Should().ContainSingle("the unreadable price is not also reported as empty");
    }

    [Theory]
    [InlineData("٤٥٠", 450)]
    [InlineData("450 ₺", 450)]
    [InlineData("1.250,50", 1250.5)]
    [InlineData("1,250.50", 1250.5)]
    [InlineData("99,9", 99.9)]
    [InlineData("450TL", 450)]
    public void Numbers_are_read_the_way_people_type_them(string text, double expected) =>
        BookImportColumns.ParseNumber(text).Should().Be((decimal)expected);

    [Theory]
    [InlineData("978-9953-52084-8", "9789953520848")]
    [InlineData(" 0-19-852663-x ", "019852663X")]
    [InlineData("٩٧٨٩٩٥٣٥٢٠٨٤٨", "9789953520848")]
    public void Isbns_are_compared_without_hyphens(string raw, string expected) =>
        BookImportColumns.NormalizeIsbn(raw).Should().Be(expected);

    [Theory]
    [InlineData("مجلد", BookFormat.Hardcover)]
    [InlineData("غلاف عادي", BookFormat.Paperback)]
    [InlineData("مجموعة بعلبة", BookFormat.BoxSet)]
    public void Formats_read_from_their_arabic_names(string text, BookFormat expected) =>
        BookImportColumns.ParseFormat(text).Should().Be(expected);
}
