using BookStore.Application.Currencies;
using System.Text.Encodings.Web;
using System.Text.Json;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Catalog.Search;
using BookStore.Application.Payments;
using BookStore.Application.Shipping;
using BookStore.Domain.Books;
using BookStore.Domain.Orders;
using BookStore.Domain.ReadingPaths;
using MediatR;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Assistant;

/// Book ids the model has legitimately seen in this exchange: returned by a
/// tool, shown in an earlier answer, or the book page the customer is on.
public sealed class ToolSession
{
    public HashSet<int> SeenBookIds { get; } = [];
}

/// Every fact «أفندي» states about the store comes through here, from the
/// database. The model has no other way to learn what the shop sells.
public sealed class AssistantToolbox(
    ISender sender,
    IBookRepository bookRepository,
    IReadingPathRepository readingPathRepository,
    IShippingZoneRepository shippingZoneRepository,
    IOptions<PaymentMethodOptions> paymentMethodOptions,
    IPriceViews priceViews)
{
    private const int SearchPageSize = 8;

    /// Relaxed escaping keeps Arabic as Arabic, not \uXXXX: fewer tokens, lower cost.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static IReadOnlyList<AiToolDefinition> Definitions { get; } = BuildDefinitions();

    public async Task<AiToolResult> RunAsync(AiToolCall call, ToolSession session, CancellationToken ct)
    {
        try
        {
            var content = call.Name switch
            {
                "search_books" => await SearchBooksAsync(call.Input, session, ct),
                "get_book" => await GetBookAsync(call.Input, session, ct),
                "get_reading_path" => await GetReadingPathAsync(call.Input, session, ct),
                "get_shipping_info" => await GetShippingInfoAsync(call.Input, ct),
                _ => Error($"Unknown tool '{call.Name}'.")
            };

            return new AiToolResult(call.Id, content, content.StartsWith("{\"error\"", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AiToolResult(call.Id, Error("The lookup failed. Answer without it or try another search."), IsError: true);
        }
    }

    // ---------- tools ----------

    private async Task<string> SearchBooksAsync(JsonElement input, ToolSession session, CancellationToken ct)
    {
        var query = GetString(input, "query");
        var category = GetString(input, "category");
        var maxPrice = GetDecimal(input, "max_price");
        var inStockOnly = GetBool(input, "in_stock_only") ?? false;

        IReadOnlyList<ReaderLevel>? levels = null;
        if (GetString(input, "level") is { } levelText)
        {
            if (!Enum.TryParse<ReaderLevel>(levelText, ignoreCase: true, out var level))
                return Error($"Unknown level '{levelText}'. Use one of: {string.Join(", ", Enum.GetNames<ReaderLevel>())}.");
            levels = [level];
        }

        var result = await sender.Send(new SearchCatalogQuery(
            query, category, null, levels, null, maxPrice, null, null,
            inStockOnly, false, null, null, 1, SearchPageSize, false), ct);

        if (!result.IsSuccess)
            return Error($"{result.Error.Code}: {result.Error.Message}");

        var books = result.Value.Results.Items;
        foreach (var b in books)
            session.SeenBookIds.Add(b.Id);

        return Serialize(new
        {
            total = result.Value.Results.TotalCount,
            results = books.Select(b => new
            {
                id = b.Id,
                marker = BookMarkers.Marker(b.Id),
                title = b.Title,
                subtitle = b.Subtitle,
                author = b.Author,
                muhaqqiqs = b.Muhaqqiqs.Select(m => m.Name).ToList(),
                category = b.Category?.Name,
                level = b.Level?.ToString(),
                volumes = b.Volumes,
                edition = b.EditionLabel,
                publisher = b.Publisher,
                price = b.Price,
                currency = b.Currency,
                inStock = b.InStock,
                summary = Shorten(b.Description, 220)
            }).ToList(),
            note = books.Count == 0
                ? "No match. Try other or fewer words, a parent category, or remove filters."
                : null
        });
    }

    private async Task<string> GetBookAsync(JsonElement input, ToolSession session, CancellationToken ct)
    {
        if (GetInt(input, "book_id") is not { } id)
            return Error("book_id is required.");

        var book = await bookRepository.GetByIdAsync(id, ct);
        if (book is null || !book.IsActive)
            return Error("No book with that id is sold here.");

        session.SeenBookIds.Add(book.Id);
        var prices = await priceViews.ForRequestAsync(ct);

        IReadOnlyList<Book> otherEditions = [];
        if (book.EditionGroupId is { } groupId)
            otherEditions = (await bookRepository.ListEditionGroupAsync(groupId, forUpdate: false, ct))
                .Where(e => e.IsActive && e.Id != book.Id)
                .ToList();

        foreach (var e in otherEditions)
            session.SeenBookIds.Add(e.Id);

        return Serialize(new
        {
            id = book.Id,
            marker = BookMarkers.Marker(book.Id),
            title = book.Title,
            subtitle = book.Subtitle,
            author = book.Author,
            publisher = book.Publisher,
            pages = book.PageCount,
            volumes = book.Volumes,
            level = book.Level?.ToString(),
            edition = book.EditionLabel,
            price = prices.Convert(book.Price.Amount, book.Price.Currency),
            currency = prices.Currency,
            inStock = book.AvailableToSell > 0,
            highlights = book.Highlights.ToList(),
            description = Shorten(book.Description, 1500),
            otherEditions = otherEditions.Select(e => new
            {
                id = e.Id,
                marker = BookMarkers.Marker(e.Id),
                edition = e.EditionLabel,
                volumes = e.Volumes,
                price = prices.Convert(e.Price.Amount, e.Price.Currency),
                inStock = e.AvailableToSell > 0
            }).ToList()
        });
    }

    private async Task<string> GetReadingPathAsync(JsonElement input, ToolSession session, CancellationToken ct)
    {
        if (GetString(input, "slug") is not { } slug)
            return Error("slug is required.");

        ReadingPath? path;
        try { path = await readingPathRepository.GetBySlugAsync(slug, ct); }
        catch (ArgumentException) { path = null; }

        if (path is null || !path.IsActive)
            return Error("No active reading path with that slug.");

        var stages = path.OrderedStages;
        var books = (await bookRepository.ListByIdsAsync(stages.Select(s => s.BookId).ToList(), ct))
            .Where(b => b.IsActive)
            .ToDictionary(b => b.Id);

        foreach (var id in books.Keys)
            session.SeenBookIds.Add(id);

        var prices = await priceViews.ForRequestAsync(ct);

        return Serialize(new
        {
            slug = path.Slug.Value,
            currency = prices.Currency,
            title = path.Title,
            description = path.Description,
            level = path.Level.ToString(),
            estimatedWeeks = path.EstimatedWeeks,
            discountPercentWhenBoughtTogether = path.DiscountPercentage,
            stages = stages.Select(s =>
            {
                books.TryGetValue(s.BookId, out var b);
                return new
                {
                    stage = s.StageNumber,
                    marker = b is null ? null : BookMarkers.Marker(b.Id),
                    title = b?.Title,
                    price = b is null ? (decimal?)null : prices.Convert(b.Price.Amount, b.Price.Currency),
                    inStock = b is null ? (bool?)null : b.AvailableToSell > 0,
                    why = s.Reason,
                    weeks = s.EstimatedWeeks
                };
            }).ToList()
        });
    }

    private async Task<string> GetShippingInfoAsync(JsonElement input, CancellationToken ct)
    {
        var code = GetString(input, "country_code")?.Trim().ToUpperInvariant();
        if (code is null || !CountryCodes.IsValid(code))
            return Error("country_code must be a 2-letter ISO code such as TR, DE or SA.");

        var zone = await shippingZoneRepository.GetByCountryCodeAsync(code, ct);
        if (zone is null)
            return Serialize(new { countryCode = code, shipsHere = false });

        var methods = paymentMethodOptions.Value;
        var prices = await priceViews.ForRequestAsync(ct);
        var cod = PaymentMethodPolicy.Check(PaymentMethod.CashOnDelivery, code, null, prices.Currency, methods);
        var zoneCurrency = zone.FlatRate.Currency;

        return Serialize(new
        {
            countryCode = code,
            shipsHere = true,
            standard = new
            {
                price = prices.Convert(zone.FlatRate.Amount, zoneCurrency),
                currency = prices.Currency,
                carrier = zone.StandardCarrier,
                minDays = zone.StandardMinDays,
                maxDays = zone.StandardMaxDays
            },
            freeStandardShippingFromBooksTotal = prices.Convert(zone.FreeShippingThreshold, zoneCurrency),
            otherOptions = zone.Options.OrderBy(o => o.DisplayOrder)
                .Select(o => new { name = o.Name, price = prices.Convert(o.Price, zoneCurrency), minDays = o.MinDays, maxDays = o.MaxDays })
                .ToList(),
            bankTransfer = methods.BankTransferEnabled,
            cashOnDelivery = cod.Available
        });
    }

    // ---------- definitions ----------

    private static IReadOnlyList<AiToolDefinition> BuildDefinitions()
    {
        var levels = JsonSerializer.Serialize(Enum.GetNames<ReaderLevel>());

        return
        [
            Define("search_books",
                "Search this shop's catalogue. The ONLY way to find books to recommend. Matches titles, authors, " +
                "muhaqqiqs and categories (Arabic works best). Returns up to 8 books with their markers.",
                $$"""
                {"type":"object","additionalProperties":false,"properties":{
                  "query":{"type":"string","description":"Search words, e.g. شرح الأربعين النووية. Optional."},
                  "category":{"type":"string","description":"A category slug from the CATEGORIES list."},
                  "level":{"type":"string","enum":{{levels}} },
                  "max_price":{"type":"number","description":"Highest price, in the customer's currency (the currency the tools return)."},
                  "in_stock_only":{"type":"boolean"}
                } }
                """),
            Define("get_book",
                "Full details of one book from this shop: description, highlights, volumes, edition, price, stock, other editions.",
                """{"type":"object","additionalProperties":false,"required":["book_id"],"properties":{"book_id":{"type":"integer"}}}"""),
            Define("get_reading_path",
                "The ordered stages of one reading path from the READING PATHS list, with each stage's book and why.",
                """{"type":"object","additionalProperties":false,"required":["slug"],"properties":{"slug":{"type":"string"}}}"""),
            Define("get_shipping_info",
                "Shipping price, delivery days, free-shipping threshold and cash-on-delivery availability for one country.",
                """{"type":"object","additionalProperties":false,"required":["country_code"],"properties":{"country_code":{"type":"string","description":"ISO 3166-1 alpha-2, e.g. TR, DE, SA."}}}""")
        ];
    }

    private static AiToolDefinition Define(string name, string description, string schema)
    {
        using var doc = JsonDocument.Parse(schema);
        return new AiToolDefinition(name, description, doc.RootElement.Clone());
    }

    // ---------- helpers ----------

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static string Error(string message) => JsonSerializer.Serialize(new { error = message }, Json);

    private static string? Shorten(string? text, int max) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text : text[..max] + "…";

    private static string? GetString(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    private static decimal? GetDecimal(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
        && v.TryGetDecimal(out var d) && d >= 0
            ? d
            : null;

    private static int? GetInt(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
        && v.TryGetInt32(out var i) && i > 0
            ? i
            : null;

    private static bool? GetBool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
        && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;
}