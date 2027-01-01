using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderExchangeRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                table: "Orders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            // Orders placed in lira before prices moved to dollars: priced at
            // the same rate C-1 used to convert the catalogue (TCMB, 31.12.2026).
            migrationBuilder.Sql("""
                UPDATE [Orders] SET [ExchangeRate] = 51.70
                WHERE [Total_Currency] = 'TRY' AND [ExchangeRate] IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                table: "Orders");
        }
    }
}