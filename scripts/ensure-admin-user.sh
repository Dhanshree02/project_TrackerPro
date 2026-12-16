#!/bin/sh
set -e
cd "$(dirname "$0")/.."

ADMIN_EMAIL="${1:-admin@talakunchi.com}"
ADMIN_CODE="${2:-TK-0000}"
ADMIN_FIRST="${3:-Admin}"
ADMIN_LAST="${4:-User}"

if [ -z "${DB_CONTAINER:-}" ]; then
  if docker ps --format '{{.Names}}' | grep -qx 'pms_uat_db'; then
    DB_CONTAINER="pms_uat_db"
    DB_NAME="${DB_NAME:-pms_uat}"
    BACKEND_CONTAINER="${BACKEND_CONTAINER:-pms-uat-backend}"
  elif docker ps --format '{{.Names}}' | grep -qx 'pms_production_db'; then
    DB_CONTAINER="pms_production_db"
    DB_NAME="${DB_NAME:-pms_production}"
    BACKEND_CONTAINER="${BACKEND_CONTAINER:-pms-production-backend}"
  else
    echo "Could not find a running pms_uat_db or pms_production_db container."
    exit 1
  fi
fi

DB_NAME="${DB_NAME:-pms_uat}"

esc() {
  printf '%s' "$1" | sed "s/'/''/g"
}

{
  printf "SET pms.admin_email = '%s';\n" "$(esc "$ADMIN_EMAIL")"
  printf "SET pms.admin_code = '%s';\n" "$(esc "$ADMIN_CODE")"
  printf "SET pms.admin_first = '%s';\n" "$(esc "$ADMIN_FIRST")"
  printf "SET pms.admin_last = '%s';\n" "$(esc "$ADMIN_LAST")"
  cat scripts/ensure-admin-user.sql
} | docker exec -i "${DB_CONTAINER}" psql -U postgres -d "${DB_NAME}" -v ON_ERROR_STOP=1

if [ -n "${BACKEND_CONTAINER:-}" ] && docker ps --format '{{.Names}}' | grep -qx "${BACKEND_CONTAINER}"; then
  echo "Backend App:Stage:"
  docker exec "${BACKEND_CONTAINER}" env | grep '^App__Stage=' || true
fi

