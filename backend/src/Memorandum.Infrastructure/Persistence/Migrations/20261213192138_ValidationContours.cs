using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ValidationContours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "max_length",
                table: "schema_fields",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "max_value",
                table: "schema_fields",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "min_value",
                table: "schema_fields",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rules",
                table: "schema_fields",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "data_version",
                table: "documents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "verified_data_version",
                table: "documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contours",
                table: "document_checks",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "data_version",
                table: "document_checks",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "max_length",
                table: "schema_fields");

            migrationBuilder.DropColumn(
                name: "max_value",
                table: "schema_fields");

            migrationBuilder.DropColumn(
                name: "min_value",
                table: "schema_fields");

            migrationBuilder.DropColumn(
                name: "rules",
                table: "schema_fields");

            migrationBuilder.DropColumn(
                name: "data_version",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "verified_data_version",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "contours",
                table: "document_checks");

            migrationBuilder.DropColumn(
                name: "data_version",
                table: "document_checks");
        }
    }
}
