using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SchemaReferenceDictionaries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "dictionaries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<string>(
                name: "reference_code",
                table: "dictionaries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_dictionaries_reference_code",
                table: "dictionaries",
                column: "reference_code");

            migrationBuilder.CreateIndex(
                name: "ux_dictionaries_reference_code_code",
                table: "dictionaries",
                columns: new[] { "reference_code", "code" },
                unique: true,
                filter: "reference_code IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_dictionaries_reference_code",
                table: "dictionaries");

            migrationBuilder.DropIndex(
                name: "ux_dictionaries_reference_code_code",
                table: "dictionaries");

            migrationBuilder.DropColumn(
                name: "reference_code",
                table: "dictionaries");

            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "dictionaries",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);
        }
    }
}
