using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DictionaryReferenceVersionIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Прежний ключ «справочник + код» не даёт двум редакциям схемы иметь
            // одинаковые коды значений: его заменяет ключ с версией схемы.
            migrationBuilder.DropIndex(
                name: "ux_dictionaries_reference_code_code",
                table: "dictionaries");

            migrationBuilder.DropIndex(
                name: "ux_dictionaries_kind_code",
                table: "dictionaries");

            migrationBuilder.CreateIndex(
                name: "ux_dictionaries_kind_code",
                table: "dictionaries",
                columns: new[] { "kind", "code" },
                unique: true,
                filter: "reference_code IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_dictionaries_kind_code",
                table: "dictionaries");

            migrationBuilder.CreateIndex(
                name: "ux_dictionaries_kind_code",
                table: "dictionaries",
                columns: new[] { "kind", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_dictionaries_reference_code_code",
                table: "dictionaries",
                columns: new[] { "reference_code", "code" },
                unique: true,
                filter: "reference_code IS NOT NULL");
        }
    }
}
