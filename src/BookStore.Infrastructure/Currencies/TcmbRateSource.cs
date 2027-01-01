using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BookStore.Application.Currencies;
using Microsoft.Extensions.Options;

namespace BookStore.Infrastructure.Currencies;

/// Reads USD ForexSelling from the Turkish central bank's daily bulletin
/// (https://www.tcmb.gov.tr/kurlar/today.xml, published ~15:30 on business days).
public sealed class TcmbRateSource(HttpClient http, IOptions<CurrencyOptions> options) : IExchangeRateSource
{
    public async Task<FetchedRate> FetchUsdTryAsync(CancellationToken ct)
    {
        string xml;
        try
        {
            using var response = await http.GetAsync(options.Value.TcmbUrl, ct);
            if (!response.IsSuccessStatusCode)
                throw new ExchangeRateSourceException($"TCMB answered {(int)response.StatusCode}.");

            xml = await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ExchangeRateSourceException($"TCMB unreachable: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ExchangeRateSourceException("TCMB timed out.", ex);
        }

        return Parse(xml);
    }

    /// Public for tests: the bulletin format, nothing else.
    public static FetchedRate Parse(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (XmlException ex)
        {
            throw new ExchangeRateSourceException("TCMB sent something that isn't XML.", ex);
        }

        var root = doc.Root;
        if (root is null || root.Name.LocalName != "Tarih_Date")
            throw new ExchangeRateSourceException("Unexpected TCMB bulletin format.");

        // Tarih="02.01.2027" (day.month.year).
        if (!DateOnly.TryParseExact((string?)root.Attribute("Tarih"), "dd.MM.yyyy", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var published))
            throw new ExchangeRateSourceException("The TCMB bulletin has no valid date.");

        var usd = root.Elements("Currency")
            .FirstOrDefault(c => (string?)c.Attribute("CurrencyCode") == "USD" || (string?)c.Attribute("Kod") == "USD")
            ?? throw new ExchangeRateSourceException("USD is missing from the TCMB bulletin.");

        var unit = decimal.TryParse((string?)usd.Element("Unit"), NumberStyles.Number, CultureInfo.InvariantCulture, out var u) && u > 0
            ? u
            : 1m;

        if (!decimal.TryParse((string?)usd.Element("ForexSelling"), NumberStyles.Number, CultureInfo.InvariantCulture, out var selling)
            || selling <= 0)
            throw new ExchangeRateSourceException("USD ForexSelling is missing or invalid in the TCMB bulletin.");

        return new FetchedRate(Math.Round(selling / unit, 6), published);
    }
}
