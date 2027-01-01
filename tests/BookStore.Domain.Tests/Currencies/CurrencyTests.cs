using BookStore.Application.Currencies;
using BookStore.Domain.Common;
using BookStore.Domain.Currencies;
using BookStore.Infrastructure.Currencies;
using FluentAssertions;

namespace BookStore.Domain.Tests.Currencies;

public class PriceViewTests
{
    // 51.70 from the bank + 2% margin = 52.734
    private static readonly PriceView Lira = PriceView.Create(CurrencyCodes.Try, CurrencyCodes.Usd, 52.734m);
    private static readonly PriceView Dollars = PriceView.Identity(CurrencyCodes.Usd);

    [Theory]
    [InlineData(10.25, 541)]   // 540.52 → 541
    [InlineData(12.50, 660)]   // 659.175 → 660
    [InlineData(1.00, 53)]     // 52.734 → 53
    [InlineData(0.00, 0)]
    public void DollarsToLira_RoundUpToTheWholeLira(decimal usd, decimal expectedTry)
    {
        Lira.FromBase(usd).Should().Be(expectedTry);
    }

    [Fact]
    public void ExactLira_IsNotPushedUp()
    {
        var view = PriceView.Create(CurrencyCodes.Try, CurrencyCodes.Usd, 50m);

        view.FromBase(10.00m).Should().Be(500m);
    }

    [Fact]
    public void SameCurrency_IsLeftAlone()
    {
        Dollars.FromBase(12.34m).Should().Be(12.34m);
        Dollars.IsConverted.Should().BeFalse();
        Lira.Convert(Money.From(541m, "TRY")).Amount.Should().Be(541m);
    }

    [Fact]
    public void LegacyLiraPrices_ShowInDollars_RoundedUpToTheCent()
    {
        var view = PriceView.Create(CurrencyCodes.Usd, CurrencyCodes.Usd, 52.734m);

        view.Convert(540m, CurrencyCodes.Try).Should().Be(10.25m); // 10.2400…
    }

    [Fact]
    public void WithoutARate_ConvertingThrows_SoNothingIsShownWrong()
    {
        var act = () => Dollars.Convert(500m, CurrencyCodes.Try);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void PercentOff_RoundsDown_SoTheTotalStaysWhole()
    {
        var total = Money.From(1623m, "TRY");

        Lira.PercentOff(total, 10).Amount.Should().Be(162m); // 162.3 → 162, pays 1461
        Dollars.PercentOff(Money.From(30.79m, "USD"), 15).Amount.Should().Be(4.61m); // 4.6185
    }

    [Theory]
    [InlineData(500, 1000)]
    [InlineData(541, 541)]
    [InlineData(1, 2000)]
    [InlineData(100, 150)]
    public void FilterBounds_MatchTheShownPrices_Exactly(decimal shownMin, decimal shownMax)
    {
        var minBase = Lira.MinToBase(shownMin);
        var maxBase = Lira.MaxToBase(shownMax);

        // Every cent from $0.01 to $50: in the range by stored price ⇔ in the range by shown price.
        for (var cents = 1; cents <= 5000; cents++)
        {
            var usd = cents / 100m;
            var shown = Lira.FromBase(usd);
            var byShown = shown >= shownMin && shown <= shownMax;
            var byStored = (minBase is null || usd >= minBase) && (maxBase is null || usd <= maxBase);

            byStored.Should().Be(byShown, $"${usd} shows as {shown} ₺");
        }
    }

    [Fact]
    public void FilterBounds_InTheBaseCurrency_AreUnchanged()
    {
        Dollars.MinToBase(12.5m).Should().Be(12.5m);
        Dollars.MaxToBase(null).Should().BeNull();
    }
}

public class ExchangeRatePolicyTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Default_AddsTwoPercent()
    {
        var policy = ExchangeRatePolicy.CreateDefault(Now);

        policy.EffectiveRate(51.70m).Should().Be(52.734m);
        policy.EffectiveRate(null).Should().BeNull();
    }

    [Fact]
    public void PinnedRate_IsUsedAsIs_UntilUnpinned()
    {
        var policy = ExchangeRatePolicy.CreateDefault(Now);

        policy.PinRate(53m, Now);
        policy.EffectiveRate(51.70m).Should().Be(53m);
        policy.EffectiveRate(null).Should().Be(53m);

        policy.UnpinRate(Now);
        policy.EffectiveRate(51.70m).Should().Be(52.734m);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(20.01)]
    public void Margin_StaysBetweenZeroAndTwenty(decimal margin)
    {
        var policy = ExchangeRatePolicy.CreateDefault(Now);

        policy.Invoking(p => p.SetMargin(margin, Now)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ARateJump_IsMeasuredInPercent()
    {
        var rate = ExchangeRate.Record(50m, ExchangeRateSource.Tcmb, new DateOnly(2027, 1, 1), Now);

        rate.ChangePercentTo(55m).Should().Be(10m);
        rate.ChangePercentTo(45m).Should().Be(10m);
    }
}

public class TcmbRateSourceTests
{
    private const string Bulletin = """
        <?xml version="1.0" encoding="UTF-8"?>
        <?xml-stylesheet type="text/xsl" href="isokur.xsl"?>
        <Tarih_Date Tarih="31.12.2026" Date="12/31/2026" Bulten_No="2026/248">
          <Currency CrossOrder="0" Kod="USD" CurrencyCode="USD">
            <Unit>1</Unit>
            <Isim>ABD DOLARI</Isim>
            <CurrencyName>US DOLLAR</CurrencyName>
            <ForexBuying>51.6093</ForexBuying>
            <ForexSelling>51.7023</ForexSelling>
            <BanknoteBuying>51.5732</BanknoteBuying>
            <BanknoteSelling>51.7799</BanknoteSelling>
            <CrossRateUSD/>
            <CrossRateOther/>
          </Currency>
          <Currency CrossOrder="1" Kod="JPY" CurrencyCode="JPY">
            <Unit>100</Unit>
            <ForexSelling>33.0120</ForexSelling>
          </Currency>
        </Tarih_Date>
        """;

    [Fact]
    public void Parse_ReadsUsdForexSelling_AndTheBulletinDate()
    {
        var rate = TcmbRateSource.Parse(Bulletin);

        rate.TryPerUsd.Should().Be(51.7023m);
        rate.PublishedOn.Should().Be(new DateOnly(2026, 12, 31));
    }

    [Theory]
    [InlineData("<html>Service unavailable</html>")]
    [InlineData("not xml at all")]
    [InlineData("<Tarih_Date Tarih=\"31.12.2026\"></Tarih_Date>")]
    [InlineData("<Tarih_Date Tarih=\"31.12.2026\"><Currency Kod=\"USD\"><ForexSelling></ForexSelling></Currency></Tarih_Date>")]
    public void Parse_RefusesAnythingElse(string xml)
    {
        var act = () => TcmbRateSource.Parse(xml);

        act.Should().Throw<ExchangeRateSourceException>();
    }
}
