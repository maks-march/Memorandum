# Shared connection-string resolver for migrations and database dump operations.
# Sets RESOLVED_CONNECTION without printing it or evaluating infra/.env as shell.

read_env_value() {
  local file="$1" key="$2" line value
  [[ -f "$file" ]] || return 1
  while IFS= read -r line || [[ -n "$line" ]]; do
    [[ "$line" =~ ^[[:space:]]*# ]] && continue
    [[ "$line" == "$key="* ]] || continue
    value="${line#*=}"
    value="${value%$'\r'}"
    if [[ "$value" == \"*\" && "$value" == *\" ]]; then
      value="${value:1:${#value}-2}"
    elif [[ "$value" == \'*\' && "$value" == *\' ]]; then
      value="${value:1:${#value}-2}"
    fi
    printf '%s' "$value"
    return 0
  done < "$file"
  return 1
}

resolve_connection() {
  local env_file="$ROOT/infra/.env" value db user password settings
  RESOLVED_CONNECTION=""

  # Explicit command environment wins over every file and inferred Compose value.
  if [[ -n "${CONNECTION:-}" ]]; then
    RESOLVED_CONNECTION="$CONNECTION"
  elif [[ -n "${ConnectionStrings__Postgres:-}" ]]; then
    RESOLVED_CONNECTION="$ConnectionStrings__Postgres"
  elif [[ -n "${POSTGRES_DB:-}" && -n "${POSTGRES_USER:-}" && -n "${POSTGRES_PASSWORD:-}" ]]; then
    RESOLVED_CONNECTION="Host=${POSTGRES_HOST:-localhost};Port=${POSTGRES_PORT:-5432};Database=$POSTGRES_DB;Username=$POSTGRES_USER;Password=$POSTGRES_PASSWORD"
  elif value="$(read_env_value "$env_file" ConnectionStrings__Postgres)" && [[ -n "$value" ]]; then
    RESOLVED_CONNECTION="$value"
  else
    # Compose .env values explicitly describe its local PostgreSQL service.
    db="$(read_env_value "$env_file" POSTGRES_DB 2>/dev/null || true)"
    user="$(read_env_value "$env_file" POSTGRES_USER 2>/dev/null || true)"
    password="$(read_env_value "$env_file" POSTGRES_PASSWORD 2>/dev/null || true)"
    if [[ -n "$db" && -n "$user" && -n "$password" ]]; then
      RESOLVED_CONNECTION="Host=localhost;Port=5432;Database=$db;Username=$user;Password=$password"
    else
      # Development appsettings contains an explicit local PostgreSQL connection.
      settings="$ROOT/backend/src/Memorandum.Api/appsettings.Development.json"
      if [[ -f "$settings" ]] && command -v python3 >/dev/null 2>&1; then
        value="$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); print(d.get("ConnectionStrings",{}).get("Postgres", ""))' "$settings" 2>/dev/null || true)"
        [[ -z "$value" ]] || RESOLVED_CONNECTION="$value"
      fi
    fi
  fi

  [[ -n "$RESOLVED_CONNECTION" ]]
}
