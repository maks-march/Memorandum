namespace Memorandum.Infrastructure.Seeding;

/// <summary>Что сделали сиды: сколько записей создано и что уже было.</summary>
public sealed record SeedReport(
    int OrganizationsCreated,
    int UsersCreated,
    int UsersSkipped,
    int SchemaVersionsCreated,
    int ProjectsCreated,
    int DocumentsCreated)
{
    public bool IsEmpty => OrganizationsCreated + UsersCreated + SchemaVersionsCreated +
                           ProjectsCreated + DocumentsCreated == 0;
}
