using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memorandum.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class XmlArtifactVersioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "data_version",
                table: "xml_artifacts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "schema_code",
                table: "xml_artifacts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "schema_version_id",
                table: "xml_artifacts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "serializer_version",
                table: "xml_artifacts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ux_xml_artifacts_document_id_sha256",
                table: "xml_artifacts",
                columns: new[] { "document_id", "sha256" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_xml_artifacts_document_id_sha256",
                table: "xml_artifacts");

            migrationBuilder.DropColumn(
                name: "data_version",
                table: "xml_artifacts");

            migrationBuilder.DropColumn(
                name: "schema_code",
                table: "xml_artifacts");

            migrationBuilder.DropColumn(
                name: "schema_version_id",
                table: "xml_artifacts");

            migrationBuilder.DropColumn(
                name: "serializer_version",
                table: "xml_artifacts");
        }
    }
}
