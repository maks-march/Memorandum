using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Memorandum.Domain.Documents;

namespace Memorandum.Infrastructure.Persistence.Configurations;

public sealed class XmlArtifactConfiguration : IEntityTypeConfiguration<XmlArtifact>
{
    public void Configure(EntityTypeBuilder<XmlArtifact> builder)
    {
        builder.ToTable("xml_artifacts");
        AuditColumns.Configure(builder);

        builder.Property(artifact => artifact.DocumentId)
            .HasColumnName("document_id")
            .IsRequired();

        builder.Property(artifact => artifact.CheckId)
            .HasColumnName("check_id")
            .IsRequired();

        builder.Property(artifact => artifact.GeneratedAt)
            .HasColumnName("generated_at")
            .IsRequired();

        builder.Property(artifact => artifact.Sha256)
            .HasColumnName("sha256")
            .HasMaxLength(XmlArtifact.Sha256Length)
            .IsRequired();

        builder.Property(artifact => artifact.SizeBytes)
            .HasColumnName("size_bytes")
            .IsRequired();

        // Содержимое файла: выгружается ровно то, что сохранили при сборке артефакта.
        builder.Property(artifact => artifact.Content)
            .HasColumnName("content")
            .HasColumnType("text")
            .IsRequired();

        // Версия схемы артефакта: нужна для заголовка X-Schema-Version при скачивании
        // и не меняется задним числом, даже если редакция выключена.
        builder.Property(artifact => artifact.SchemaVersionId)
            .HasColumnName("schema_version_id")
            .IsRequired();

        builder.Property(artifact => artifact.SchemaCode)
            .HasColumnName("schema_code")
            .HasMaxLength(XmlArtifact.SchemaCodeMaxLength)
            .IsRequired();

        // По версии сериализатора видно, по каким правилам собран файл.
        builder.Property(artifact => artifact.SerializerVersion)
            .HasColumnName("serializer_version")
            .IsRequired();

        builder.Property(artifact => artifact.DataVersion)
            .HasColumnName("data_version")
            .IsRequired();

        builder.Ignore(artifact => artifact.SuggestedFileName);
        builder.Ignore(artifact => artifact.Location);

        // Хеш уникален внутри документа: повторная сборка того же файла не плодит дубли.
        builder.HasIndex(artifact => new { artifact.DocumentId, artifact.Sha256 })
            .HasDatabaseName("ux_xml_artifacts_document_id_sha256")
            .IsUnique();

        // Артефакт ссылается на проверку, по которой собран.
        builder.HasOne(artifact => artifact.Check)
            .WithMany()
            .HasForeignKey(artifact => artifact.CheckId)
            .HasConstraintName("fk_xml_artifacts_document_checks")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(artifact => new { artifact.DocumentId, artifact.GeneratedAt })
            .HasDatabaseName("ix_xml_artifacts_document_id_generated_at");
    }
}
