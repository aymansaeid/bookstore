using BookStore.Api.Common;
using BookStore.Application.Books;
using BookStore.Application.Books.Commands;
using BookStore.Application.Books.Import;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Abstractions.Storage;
using BookStore.Application.Common;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookStore.Api.Controllers;

public sealed record ApplyBookImportRequest(IReadOnlyList<BookImportRow> Rows);

public sealed record CoverUploadResultDto(string Isbn, int BookId, string Title, bool IsCover);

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

    /// One cover photo. The file name is the book's ISBN: 9789953520848.jpg is its
    /// cover (replacing any earlier one), 9789953520848-2.jpg another photo of it.
    [HttpPost("covers")]
    [RequestSizeLimit(ImageValidation.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(CoverUploadResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadCover(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > ImageValidation.MaxSizeBytes)
            return BookErrors.InvalidImage.ToProblem();

        if (CoverFileName.Parse(file.FileName) is not var (isbn, isCover))
            return Problem(ImportErrors.NoIsbnInName(file.FileName));

        var book = await books.FindByIsbnAsync(isbn, ct);
        if (book is null)
            return Problem(ImportErrors.UnknownIsbn(isbn));

        // Only a cover this import put there (alt text = the title) is replaced.
        // A cover chosen in the editor, or an extra photo that became the cover
        // because it arrived first, stays in the gallery.
        var oldCoverId = book.Images.FirstOrDefault(i => i.IsCover && i.AltText == book.Title)?.Id;
        var altText = isCover ? book.Title : $"{book.Title} — صورة إضافية";

        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        if (await stream.ReadAsync(header, ct) < 12 || !ImageValidation.HasValidImageSignature(header, out var contentType))
            return BookErrors.InvalidImage.ToProblem();
        stream.Position = 0;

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
        {
            var removed = await sender.Send(new DeleteBookImageCommand(book.Id, previous), ct);
            if (removed.IsFailure)
                logger.LogWarning("Old cover {ImageId} of book {BookId} was not removed: {Error}",
                    previous, book.Id, removed.Error.Code);
        }

        return Ok(new CoverUploadResultDto(isbn, book.Id, book.Title, isCover));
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
}

public static class ImportErrors
{
    public static readonly Error FileMissing = Error.Validation("Import.FileMissing", "اختر ملف Excel (حتى ١٠ ميغابايت).");
    public static readonly Error NotXlsx = Error.Validation("Import.NotXlsx",
        "يجب أن يكون الملف بصيغة ‎.xlsx. إذا كان ‎.xls أو ‎.csv فافتحه في Excel واحفظه بصيغة ‎.xlsx.");
    public static readonly Error TooManyRows = Error.Validation("Import.TooManyRows",
        $"أرسل من 1 إلى {AdminBookImportController.MaxRowsPerRequest} كتاباً في كل مرة.");

    public static Error NoIsbnInName(string fileName) => Error.Validation("Import.NoIsbnInFileName",
        $"اسم الصورة «{fileName}» يجب أن يكون رقم ISBN الكتاب، مثلاً 9789953520848.jpg.");

    public static Error UnknownIsbn(string isbn) => Error.NotFound("Import.UnknownIsbn",
        $"لا يوجد كتاب بالـ ISBN {isbn}. استورد بيانات الكتاب أولاً.");
}
