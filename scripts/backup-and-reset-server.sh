#!/bin/sh
set -e
cd "$(dirname "$0")/.."

BACKUP_DIR="${BACKUP_DIR:-$HOME/db_backups}"
AUTO_CONFIRM="${1:-}"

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
    echo "Set DB_CONTAINER, DB_NAME, and BACKEND_CONTAINER manually, then retry."
    exit 1
  fi
fi

DB_NAME="${DB_NAME:-pms_uat}"
TS="$(date +%F_%H%M)"
DUMP_FILE="${BACKUP_DIR}/${DB_NAME}_${TS}.dump"
SQL_FILE="${BACKUP_DIR}/${DB_NAME}_${TS}.sql"

echo "Target container : ${DB_CONTAINER}"
echo "Target database  : ${DB_NAME}"
echo "Backup folder    : ${BACKUP_DIR}"

mkdir -p "${BACKUP_DIR}"

echo "1/4 Taking compressed custom backup (${DUMP_FILE})..."
docker exec "${DB_CONTAINER}" pg_dump -U postgres -d "${DB_NAME}" -Fc -f "/tmp/backup_${TS}.dump"
docker cp "${DB_CONTAINER}:/tmp/backup_${TS}.dump" "${DUMP_FILE}"
docker exec "${DB_CONTAINER}" rm -f "/tmp/backup_${TS}.dump"

echo "2/4 Taking plain SQL backup (${SQL_FILE})..."
docker exec -t "${DB_CONTAINER}" pg_dump -U postgres -d "${DB_NAME}" > "${SQL_FILE}"

if [ ! -s "${DUMP_FILE}" ] || [ ! -s "${SQL_FILE}" ]; then
  echo "Backup verification failed: one or both backup files are missing or empty."
  exit 1
fi
ls -lh "${DUMP_FILE}" "${SQL_FILE}"

if [ "${AUTO_CONFIRM}" != "--yes" ]; then
  printf "Backups verified. Type RESET to clear customers, projects, and non-Admin resources in %s: " "${DB_NAME}"
  read -r REPLY
  if [ "${REPLY}" != "RESET" ]; then
    echo "Aborted after backup. Database was NOT modified."
    exit 1
  fi
fi

echo "3/4 Applying scripts/reset-spoc-handoff.sql..."
docker exec -i "${DB_CONTAINER}" psql -U postgres -d "${DB_NAME}" -v ON_ERROR_STOP=1 < scripts/reset-spoc-handoff.sql

echo "4/4 Verifying remaining counts..."
docker exec -i "${DB_CONTAINER}" psql -U postgres -d "${DB_NAME}" -c "
SELECT 'auth.tbl_users (kept)' AS table_name, COUNT(*) AS rows FROM auth.tbl_users
UNION ALL SELECT 'resource.tbl_employees', COUNT(*) FROM resource.tbl_employees
UNION ALL SELECT 'customer.tbl_clients', COUNT(*) FROM customer.tbl_clients
UNION ALL SELECT 'project.tbl_projects', COUNT(*) FROM project.tbl_projects
UNION ALL SELECT 'action.tbl_notifications', COUNT(*) FROM action.tbl_notifications
UNION ALL SELECT 'master.mst_departments (kept)', COUNT(*) FROM master.mst_departments
UNION ALL SELECT 'auth.tbl_roles (kept)', COUNT(*) FROM auth.tbl_roles;
"

if [ -n "${BACKEND_CONTAINER:-}" ] && docker ps --format '{{.Names}}' | grep -qx "${BACKEND_CONTAINER}"; then
  echo "Restarting ${BACKEND_CONTAINER}..."
  docker restart "${BACKEND_CONTAINER}" >/dev/null
fi

echo "Done. Backups saved at:"
echo "  ${DUMP_FILE}"
echo "  ${SQL_FILE}"
