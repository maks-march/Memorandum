using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Memorandum.Domain.Documents;

namespace Memorandum.Infrastructure.Persistence.Configurations;

public sealed class DocumentCheckConfiguration : IEntityTypeConfiguration<DocumentCheck>
{
    public void Configure(EntityTypeBuilder<DocumentCheck> builder)
    {
        builder.ToTable("document_checks");
        AuditColumns.Configure(builder);

        builder.Property(check => check.DocumentId)
            .HasColumnName("document_id")
            .IsRequired();

        builder.Property(check => check.SchemaVersionId)
            .HasColumnName("schema_version_id")
            .IsRequired();

        builder.Property(check => check.CheckedAt)
            .HasColumnName("checked_at")
            .IsRequired();

        builder.Property(check => check.Ok)
            .HasColumnName("ok")
            .IsRequired();

        builder.Property(check => check.ErrorCount)
            .HasColumnName("error_count")
            .IsRequired();

        builder.Property(check => check.WarningCount)
            .HasColumnName("warning_count")
            .IsRequired();

        // Контуры проверки: список кодов строкой через запятую — значений немного.
        builder.Property(check => check.Contours)
            .HasColumnName("contours")
            .HasMaxLength(60)
            .HasConversion(
                contours => string.Join(',', contours.Select(contour => contour.ToString())),
                value => value.Length == 0
                    ? new List<DocumentContour>()
                    : value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(contour => Enum.Parse<DocumentContour>(contour))
                        .ToList(),
                new ValueComparer<IReadOnlyCollection<DocumentContour>>(
                    (left, right) => left!.SequenceEqual(right!),
                    contours => contours.Aggregate(0, (hash, contour) => HashCode.Combine(hash, contour)),
                    contours => contours.ToList()))
            .IsRequired();

        // Версия содержимого, которую проверили: по ней видно, устарел ли результат.
        builder.Property(check => check.DataVersion)
            .HasColumnName("data_version")
            .IsRequired();

        // Замечания проверки: структуру задаёт валидатор, поэтому jsonb.
        builder.Property(check => check.IssuesJson)
            .HasColumnName("issues_json")
            .HasColumnType("jsonb")
            .IsRequired();

        // XML проверки: из него собирается артефакт, поэтому он хранится вместе с результатом.
        builder.Property(check => check.XmlText)
            .HasColumnName("xml_text")
            .HasColumnType("text");

        // Разобранные замечания — вычисляемое свойство, в БД только JSON.
        builder.Ignore(check => check.Issues);

        builder.HasOne(check => check.SchemaVersion)
            .WithMany()
            .HasForeignKey(check => check.SchemaVersionId)
            .HasConstraintName("fk_document_checks_schema_versions")
            .OnDelete(DeleteBehavior.Restrict);

        // История проверок читается от свежих к старым.
        builder.HasIndex(check => new { check.DocumentId, check.CheckedAt })
            .HasDatabaseName("ix_document_checks_document_id_checked_at");
    }
}
