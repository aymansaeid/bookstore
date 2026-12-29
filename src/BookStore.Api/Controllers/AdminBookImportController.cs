using BookStore.Api.Common;
using BookStore.Application.Books;
using BookStore.Application.Books.Commands;
using BookStore.Application.Books.Import;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Abstractions.Storage;
using BookStore.Application.Common;
using BookStore.Domain.Books;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookStore.Api.Controllers;

public sealed record ApplyBookImportRequest(IReadOnlyList<BookImportRow> Rows);

/// `Label`: the photo type for an extra photo (null for a cover). `Replaced`:
/// an earlier photo of the same type was swapped for this one.
public sealed record CoverUploadResultDto(string Isbn, int BookId, string Title, bool IsCover, string? Label = null, bool Replaced = false);

/// Adding many books at once: an Excel file for the data, then the cover photos
/// named by ISBN. The page sends both in small batches, so no request runs long.
[ApiController]
[Route("api/admin/books")]
[Authorize(Roles = nameof(AdminRole.Admin))]
public sealed class AdminBookImportController(
    ISender sender,
    IBookSpreadsheet spreadsheet,
    IBookRepository books,
    IServiceScopeFactory scopes,
    ILogger<AdminBookImportController> logger)
    : ControllerBase
{
    public const int MaxRowsPerRequest = 50;
    public const int MaxLabelLength = 40;
    private const long MaxFileBytes = 10 * 1024 * 1024;
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("import/template")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Template(CancellationToken ct)
    {
        var result = await sender.Send(new GetBookImportTemplateQuery(), ct);
        return result.IsSuccess ? File(result.Value, XlsxType, "kitap-efendi-books.xlsx") : result.ToActionResult();
    }

    /// Reads the file and says what importing it would do. Saves nothing.
    [HttpPost("import/preview")]
    [RequestSizeLimit(MaxFileBytes)]
    [ProducesResponseType(typeof(BookImportPreviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Preview(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > MaxFileBytes)
            return Problem(ImportErrors.FileMissing);

        await using var stream = file.OpenReadStream();

        // An .xlsx file is a zip: it starts with "PK". An old .xls or a CSV doesn't.
        var signature = new byte[2];
        if (await stream.ReadAsync(signature, ct) < 2 || signature[0] != 'P' || signature[1] != 'K')
            return Problem(ImportErrors.NotXlsx);
        stream.Position = 0;

        var sheet = spreadsheet.Read(stream);
        return (await sender.Send(new PreviewBookImportQuery(sheet), ct)).ToActionResult();
    }

    /// Imports up to 50 rows from the preview. Each row succeeds or fails on its own.
    [HttpPost("import/apply")]
    [ProducesResponseType(typeof(IReadOnlyList<BookImportRowResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Apply(ApplyBookImportRequest request, CancellationToken ct)
    {
        if (request.Rows is not { Count: > 0 and <= MaxRowsPerRequest })
            return Problem(ImportErrors.TooManyRows);

        var results = new List<BookImportRowResultDto>();
        foreach (var row in request.Rows)
        {
            // Each row gets its own scope (its own DbContext): a row that fails
            // halfway leaves nothing behind for the next row to save by accident.
            await using var scope = scopes.CreateAsyncScope();
            var rowSender = scope.ServiceProvider.GetRequiredService<ISender>();
            try
            {
                var result = await rowSender.Send(new ImportBookRowCommand(row), ct);
                results.Add(result.IsSuccess
                    ? result.Value
                    : Failed(row, result.Error.Message));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Book import failed on row {RowNumber}", row.RowNumber);
                results.Add(Failed(row, "حدث خطأ ولم يُحفظ هذا الكتاب. أعد المحاولة، وإذا تكرر فأرسل رقم السطر للدعم."));
            }
        }

        return Ok(results);
    }

    /// One photo, named by the book's ISBN.
    /// Without `label`: 9789953520848.jpg is the cover (replacing any earlier one),
    /// 9789953520848-2.jpg another photo of it.
    /// With `label` ("كعب الكتاب"): always an extra gallery photo of that type, even
    /// named with the plain ISBN, so a folder of spines never touches the covers.
    /// Sending the same type again replaces that photo instead of adding a copy.
    [HttpPost("covers")]
    [RequestSizeLimit(ImageValidation.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(CoverUploadResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadCover(IFormFile file, [FromQuery] string? label, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > ImageValidation.MaxSizeBytes)
            return BookErrors.InvalidImage.ToProblem();

        label = label?.Trim();
        if (label is { Length: 0 })
            label = null;
        if (label is { Length: > MaxLabelLength } || label?.Any(char.IsControl) == true)
            return Problem(ImportErrors.BadLabel);

        if (CoverFileName.Parse(file.FileName) is not var (isbn, isCover))
            return Problem(ImportErrors.NoIsbnInName(file.FileName));

        var book = await books.FindByIsbnAsync(isbn, ct);
        if (book is null)
            return Problem(ImportErrors.UnknownIsbn(isbn));

        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        if (await stream.ReadAsync(header, ct) < 12 || !ImageValidation.HasValidImageSignature(header, out var contentType))
            return BookErrors.InvalidImage.ToProblem();
        stream.Position = 0;

        return label is null
            ? await UploadCoverAsync(book, isbn, isCover, stream, contentType, ct)
            : await UploadExtraAsync(book, isbn, label, CoverFileName.PhotoNumber(file.FileName), stream, contentType, ct);
    }

    private async Task<IActionResult> UploadCoverAsync(
        Book book, string isbn, bool isCover, Stream stream, string contentType, CancellationToken ct)
    {
        // Only a cover this import put there (alt text = the title) is replaced.
        // A cover chosen in the editor, or an extra photo that became the cover
        // because it arrived first, stays in the gallery.
        var oldCoverId = book.Images.FirstOrDefault(i => i.IsCover && i.AltText == book.Title)?.Id;
        var altText = isCover ? book.Title : $"{book.Title} — صورة إضافية";

        var uploaded = await sender.Send(new UploadBookImageCommand(book.Id, stream, contentType, altText), ct);
        if (uploaded.IsFailure)
            return uploaded.ToActionResult();

        // The plain-ISBN photo IS the cover: it replaces the old one, so sending
        // the same folder twice (after a dropped connection, say) leaves one
        // cover per book, not two. Extra photos ("-2") are only ever added.
        if (isCover && book.Images.Count > 1)
        {
            var cover = await sender.Send(new SetBookCoverImageCommand(book.Id, uploaded.Value.Id), ct);
            if (cover.IsFailure)
                return cover.ToActionResult();
        }

        if (isCover && oldCoverId is { } previous)
            await RemoveAsync(book.Id, previous, ct);

        return Ok(new CoverUploadResultDto(isbn, book.Id, book.Title, isCover));
    }

    private async Task<IActionResult> UploadExtraAsync(
        Book book, string isbn, string label, int? number, Stream stream, string contentType, CancellationToken ct)
    {
        // The alt text names the photo ("زاد المعاد — كعب الكتاب"): read aloud by
        // screen readers, and how a later upload of the same type finds this one.
        var altText = number is > 1 ? $"{book.Title} — {label} {number}" : $"{book.Title} — {label}";
        var previous = book.Images.FirstOrDefault(i => i.AltText == altText);
        var previousId = previous?.Id;
        var previousWasCover = previous?.IsCover == true;

        // A full gallery has no room for the new photo before the old one goes.
        if (previousId is { } full && book.Images.Count >= Book.MaxImages)
        {
            await RemoveAsync(book.Id, full, ct);
            previousId = null;
        }

        var uploaded = await sender.Send(new UploadBookImageCommand(book.Id, stream, contentType, altText), ct);
        if (uploaded.IsFailure)
            return uploaded.ToActionResult();

        if (previousId is { } old)
        {
            // It was the cover only because it arrived before any cover did: keep
            // the book's picture in place until a real cover comes.
            if (previousWasCover)
                await sender.Send(new SetBookCoverImageCommand(book.Id, uploaded.Value.Id), ct);
            await RemoveAsync(book.Id, old, ct);
        }

        return Ok(new CoverUploadResultDto(isbn, book.Id, book.Title, false, label, previous is not null));
    }

    private async Task RemoveAsync(int bookId, int imageId, CancellationToken ct)
    {
        var removed = await sender.Send(new DeleteBookImageCommand(bookId, imageId), ct);
        if (removed.IsFailure)
            logger.LogWarning("Image {ImageId} of book {BookId} was not removed: {Error}", imageId, bookId, removed.Error.Code);
    }

    private static BookImportRowResultDto Failed(BookImportRow row, string message) =>
        new(row.RowNumber, BookImportOutcome.Failed, null, row.Title ?? string.Empty, message);

    private ObjectResult Problem(Error error) => (ObjectResult)error.ToProblem();
}

public static class CoverFileName
{
    /// "9789953520848.jpg" → (isbn, cover). "978-9953-52084-8 (2).jpg" or
    /// "9789953520848-2.jpg" → (isbn, extra photo). Null when there's no ISBN.
    public static (string Isbn, bool IsCover)? Parse(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).Trim();
        name = BookImportColumns.ToAsciiDigits(name);

        // The ISBN is the leading run of digits, hyphens and X; anything after
        // "_", " " or a second "-" group that isn't part of it marks an extra photo.
        var extra = name.IndexOfAny(['_', ' ', '(', '.']);
        var head = extra >= 0 ? name[..extra] : name;

        var parts = head.Split('-');
        var isbn = BookImportColumns.NormalizeIsbn(head);
        var isCover = extra < 0;

        // "9789953520848-2": the last group is short and the rest is a full ISBN.
        if (parts.Length > 1 && parts[^1].Length <= 2 && BookImportColumns.NormalizeIsbn(string.Join("", parts[..^1])) is
                { Length: 10 or 13 } withoutSuffix)
        {
            isbn = withoutSuffix;
            isCover = false;
        }

        return isbn.Length is 10 or 13 ? (isbn, isCover) : null;
    }

    /// The photo's number when the name has one: "…-2.jpg" and "… (2).jpg" → 2.
    public static int? PhotoNumber(string fileName)
    {
        var name = BookImportColumns.ToAsciiDigits(Path.GetFileNameWithoutExtension(fileName).Trim());
        var match = System.Text.RegularExpressions.Regex.Match(name, @"(?:-|\(|_|\s)(\d{1,2})\)?$");
        return match.Success && Parse(fileName) is { IsCover: false } ? int.Parse(match.Groups[1].Value) : null;
    }
}

public static class ImportErrors
{
    public static readonly Error FileMissing = Error.Validation("Import.FileMissing", "اختر ملف Excel (حتى ١٠ ميغابايت).");
    public static readonly Error NotXlsx = Error.Validation("Import.NotXlsx",
        "يجب أن يكون الملف بصيغة ‎.xlsx. إذا كان ‎.xls أو ‎.csv فافتحه في Excel واحفظه بصيغة ‎.xlsx.");
    public static readonly Error TooManyRows = Error.Validation("Import.TooManyRows",
        $"أرسل من 1 إلى {AdminBookImportController.MaxRowsPerRequest} كتاباً في كل مرة.");

    public static readonly Error BadLabel = Error.Validation("Import.BadLabel",
        $"نوع الصورة يجب أن يكون نصاً قصيراً، حتى {AdminBookImportController.MaxLabelLength} حرفاً.");

    public static Error NoIsbnInName(string fileName) => Error.Validation("Import.NoIsbnInFileName",
        $"اسم الصورة «{fileName}» يجب أن يكون رقم ISBN الكتاب، مثلاً 9789953520848.jpg.");

    public static Error UnknownIsbn(string isbn) => Error.NotFound("Import.UnknownIsbn",
        $"لا يوجد كتاب بالـ ISBN {isbn}. استورد بيانات الكتاب أولاً.");
}
