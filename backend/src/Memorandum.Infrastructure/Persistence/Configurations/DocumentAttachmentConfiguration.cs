using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Memorandum.Domain.Documents;

namespace Memorandum.Infrastructure.Persistence.Configurations;

public sealed class DocumentAttachmentConfiguration : IEntityTypeConfiguration<DocumentAttachment>
{
    public void Configure(EntityTypeBuilder<DocumentAttachment> builder)
    {
        builder.ToTable("attachments");
        AuditColumns.Configure(builder);

        builder.Property(attachment => attachment.DocumentId)
            .HasColumnName("document_id")
            .IsRequired();

        builder.Property(attachment => attachment.OrganizationId)
            .HasColumnName("organization_id")
            .IsRequired();

        builder.Property(attachment => attachment.FileName)
            .HasColumnName("file_name")
            .HasMaxLength(DocumentAttachment.FileNameMaxLength)
            .IsRequired();

        builder.Property(attachment => attachment.ContentType)
            .HasColumnName("content_type")
            .HasMaxLength(DocumentAttachment.ContentTypeMaxLength)
            .IsRequired();

        builder.Property(attachment => attachment.SizeBytes)
            .HasColumnName("size_bytes")
            .IsRequired();

        builder.Property(attachment => attachment.Sha256)
            .HasColumnName("sha256")
            .HasMaxLength(DocumentAttachment.Sha256Length)
            .IsRequired();

        // Код раздела хранится строкой: перечни разделов меняются вместе с каталогом полей.
        builder.Property(attachment => attachment.Section)
            .HasColumnName("section")
            .HasMaxLength(DocumentAttachment.SectionMaxLength)
            .HasConversion<string>()
            .IsRequired();

        builder.Property(attachment => attachment.FieldId)
            .HasColumnName("field_id")
            .HasMaxLength(DocumentAttachment.FieldIdMaxLength);

        builder.Property(attachment => attachment.RowIndex)
            .HasColumnName("row_index");

        builder.Property(attachment => attachment.UploadedByUserId)
            .HasColumnName("uploaded_by_user_id");

        builder.Property(attachment => attachment.UploadedBy)
            .HasColumnName("uploaded_by")
            .HasMaxLength(200);

        builder.Property(attachment => attachment.UploadedAt)
            .HasColumnName("uploaded_at")
            .IsRequired();

        builder.Property(attachment => attachment.StorageKey)
            .HasColumnName("storage_key")
            .HasMaxLength(200)
            .IsRequired();

        // Файл у документа один: повторная загрузка того же файла не плодит записи.
        builder.HasIndex(attachment => new { attachment.DocumentId, attachment.Sha256 })
            .HasDatabaseName("ux_attachments_document_id_sha256")
            .IsUnique();

        builder.HasIndex(attachment => new { attachment.DocumentId, attachment.Section })
            .HasDatabaseName("ix_attachments_document_id_section");

        builder.HasOne(attachment => attachment.Document)
            .WithMany(document => document.Attachments)
            .HasForeignKey(attachment => attachment.DocumentId)
            .HasConstraintName("fk_attachments_documents")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
