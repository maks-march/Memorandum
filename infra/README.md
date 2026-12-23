# Development PostgreSQL dump

The dev auto Compose overlay expects a PostgreSQL custom-format, data-only archive at `dev.dump` in this directory. The archive is intentionally ignored by Git because it may contain personal or sensitive data.

Create a compatible archive, for example:

```bash
pg_dump --format=custom --data-only --no-owner --no-acl \
  --exclude-table-data='public."__EFMigrationsHistory"' \
  --exclude-table-data='public._infra_dev_dump_state' \
  --dbname="$CONNECTION" --file=infra/dumps/dev.dump
```

Then start the dev stack and run the one-shot Compose service:

```bash
docker compose -f infra/docker-compose.dev.yml \
  -f infra/docker-compose.dev.auto.yml run --rm restore-dev-dump
```

The service applies the EF migrations first, then restores the dump only if the database is empty. It records a marker so repeat runs do not import the same dump again. It never resets a database and is not for production.

For a dump elsewhere, prefix the command with `DEV_DATABASE_DUMP=/absolute/path/to/dev.dump`.
