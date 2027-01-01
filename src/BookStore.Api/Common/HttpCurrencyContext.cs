using BookStore.Application.Abstractions;
using BookStore.Application.Currencies;
using BookStore.Domain.Currencies;
using Microsoft.Extensions.Options;

namespace BookStore.Api.Common;

/// The currency a request shows prices in: the X-Currency header (the
/// storefront sends the visitor's choice on every call), else ?currency=,
/// else the default for the request's language (ar/tr → TRY, en → USD).
public sealed class HttpCurrencyContext(
    IHttpContextAccessor accessor, ILanguageContext languageContext, IOptions<CurrencyOptions> options) : ICurrencyContext
{
    public const string HeaderName = "X-Currency";

    private string? _resolved;

    public string Current => _resolved ??= Resolve();

    private string Resolve()
    {
        var request = accessor.HttpContext?.Request;
        if (request is not null)
        {
            if (CurrencyCodes.TryNormalize(request.Headers[HeaderName].ToString(), out var fromHeader))
                return fromHeader;
            if (CurrencyCodes.TryNormalize(request.Query["currency"].ToString(), out var fromQuery))
                return fromQuery;
        }

        return options.Value.DefaultFor(languageContext.Current);
    }
}
