using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCurrencies : Migration
    {
        /// TRY per USD used for the one-time conversion (TCMB, 31.12.2026).
        private const string LegacyTryPerUsd = "51.70";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeRatePolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    MarginPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    ManualRate = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    ManualRateSetAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRatePolicies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExchangeRates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BaseCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    QuoteCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PublishedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    RetrievedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRates", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ExchangeRatePolicies",
                columns: new[] { "Id", "ManualRate", "ManualRateSetAtUtc", "MarginPercent", "UpdatedAtUtc" },
                values: new object[] { 1, null, null, 2m, new DateTimeOffset(new DateTime(2027, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_Source_BaseCurrency_QuoteCurrency_PublishedOn",
                table: "ExchangeRates",
                columns: new[] { "Source", "BaseCurrency", "QuoteCurrency", "PublishedOn" },
                unique: true);

            // One-time move of prices kept in lira to dollars (the new base
            // currency), at the TCMB rate of 31 Dec 2026, rounded UP to the cent.
            // Orders keep the currency they were placed in.
            migrationBuilder.Sql($"""
                UPDATE [ShippingOptions] SET [Price] = CEILING([Price] / {LegacyTryPerUsd} * 100) / 100
                WHERE [ShippingZoneId] IN (SELECT [Id] FROM [ShippingZones] WHERE [Currency] = 'TRY');

                UPDATE [ShippingZones]
                SET [FlatRate] = CEILING([FlatRate] / {LegacyTryPerUsd} * 100) / 100,
                    [FreeShippingThreshold] = CEILING([FreeShippingThreshold] / {LegacyTryPerUsd} * 100) / 100,
                    [Currency] = 'USD'
                WHERE [Currency] = 'TRY';

                UPDATE [Books]
                SET [Price] = CEILING([Price] / {LegacyTryPerUsd} * 100) / 100,
                    [CompareAtPrice] = CEILING([CompareAtPrice] / {LegacyTryPerUsd} * 100) / 100,
                    [Currency] = 'USD'
                WHERE [Currency] = 'TRY';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                UPDATE [ShippingOptions] SET [Price] = ROUND([Price] * {LegacyTryPerUsd}, 0)
                WHERE [ShippingZoneId] IN (SELECT [Id] FROM [ShippingZones] WHERE [Currency] = 'USD');

                UPDATE [ShippingZones]
                SET [FlatRate] = ROUND([FlatRate] * {LegacyTryPerUsd}, 0),
                    [FreeShippingThreshold] = ROUND([FreeShippingThreshold] * {LegacyTryPerUsd}, 0),
                    [Currency] = 'TRY'
                WHERE [Currency] = 'USD';

                UPDATE [Books]
                SET [Price] = ROUND([Price] * {LegacyTryPerUsd}, 0),
                    [CompareAtPrice] = ROUND([CompareAtPrice] * {LegacyTryPerUsd}, 0),
                    [Currency] = 'TRY'
                WHERE [Currency] = 'USD';
                """);

            migrationBuilder.DropTable(
                name: "ExchangeRatePolicies");

            migrationBuilder.DropTable(
                name: "ExchangeRates");
        }
    }
}