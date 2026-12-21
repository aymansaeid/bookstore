using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookStore.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Full-text index on Books.SearchText. Skipped where SQL Server has no
    /// Full-Text component (LocalDB): search falls back to LIKE there. Installed
    /// it later? Run the same SQL by hand, see docs/production-setup.md.
    /// </summary>
    [DbContext(typeof(BookStoreDbContext))]
    [Migration("20261221100000_AddCatalogFullTextIndex")]
    public partial class AddCatalogFullTextIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EXEC: these statements don't even compile on servers without Full-Text.
            // suppressTransaction: SQL Server refuses them inside a transaction.
            //
            // LANGUAGE 0 (neutral) and no stop words: the text is already
            // normalised by SearchNormalizer and mixes Arabic, Turkish and English.
            migrationBuilder.Sql(
                """
                IF CONVERT(int, SERVERPROPERTY('IsFullTextInstalled')) = 1
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE [name] = N'BookStoreCatalog')
                        EXEC (N'CREATE FULLTEXT CATALOG [BookStoreCatalog]');

                    IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE [object_id] = OBJECT_ID(N'dbo.Books'))
                        EXEC (N'CREATE FULLTEXT INDEX ON [dbo].[Books] ([SearchText] LANGUAGE 0)
                                KEY INDEX [PK_Books] ON [BookStoreCatalog]
                                WITH (CHANGE_TRACKING = AUTO, STOPLIST = OFF)');
                END
                """,
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE [object_id] = OBJECT_ID(N'dbo.Books'))
                    EXEC (N'DROP FULLTEXT INDEX ON [dbo].[Books]');
                IF EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE [name] = N'BookStoreCatalog')
                    EXEC (N'DROP FULLTEXT CATALOG [BookStoreCatalog]');
                """,
                suppressTransaction: true);
        }
    }
}
