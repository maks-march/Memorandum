using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SchemaRegistryAndCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "effective_to",
                table: "schema_versions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_public",
                table: "schema_versions",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "manifest_version",
                table: "schema_versions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "registry_code",
                table: "schema_versions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "effective_to",
                table: "schema_versions");

            migrationBuilder.DropColumn(
                name: "is_public",
                table: "schema_versions");

            migrationBuilder.DropColumn(
                name: "manifest_version",
                table: "schema_versions");

            migrationBuilder.DropColumn(
                name: "registry_code",
                table: "schema_versions");
        }
    }
}
