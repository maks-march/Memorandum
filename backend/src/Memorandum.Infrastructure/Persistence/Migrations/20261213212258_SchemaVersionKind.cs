using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SchemaVersionKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_schema_versions_code",
                table: "schema_versions");

            migrationBuilder.DropIndex(
                name: "ux_schema_versions_is_default",
                table: "schema_versions");

            // До разделения видов комплект был один — пояснительная записка.
            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "schema_versions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "explanatory-note");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "documents",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "explanatory-note");

            migrationBuilder.CreateIndex(
                name: "ux_schema_versions_kind_code",
                table: "schema_versions",
                columns: new[] { "kind", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_schema_versions_kind_default",
                table: "schema_versions",
                columns: new[] { "kind", "is_default" },
                unique: true,
                filter: "is_default");

            migrationBuilder.CreateIndex(
                name: "ix_documents_kind_status",
                table: "documents",
                columns: new[] { "kind", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_schema_versions_kind_code",
                table: "schema_versions");

            migrationBuilder.DropIndex(
                name: "ux_schema_versions_kind_default",
                table: "schema_versions");

            migrationBuilder.DropIndex(
                name: "ix_documents_kind_status",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "schema_versions");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "documents");

            migrationBuilder.CreateIndex(
                name: "ux_schema_versions_code",
                table: "schema_versions",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_schema_versions_is_default",
                table: "schema_versions",
                column: "is_default",
                unique: true,
                filter: "is_default");
        }
    }
}
