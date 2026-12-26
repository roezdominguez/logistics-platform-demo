#!/bin/bash
# Aplica los scripts 0*.sql en orden. Todos son idempotentes, así que se puede repetir sin riesgo.
set -euo pipefail

SQLCMD=/opt/mssql-tools18/bin/sqlcmd

for i in $(seq 1 30); do
  if "$SQLCMD" -C -S sqlserver -U sa -P "$MSSQL_SA_PASSWORD" -Q "SELECT 1" -b -o /dev/null; then
    break
  fi
  echo "Esperando a SQL Server ($i/30)..."
  sleep 2
done

for f in /scripts/0*.sql; do
  echo "Aplicando $(basename "$f")"
  # -I activa QUOTED_IDENTIFIER, necesario para el índice filtrado de idempotencia.
  "$SQLCMD" -C -I -b -S sqlserver -U sa -P "$MSSQL_SA_PASSWORD" -i "$f" -v APP_DB_PASSWORD="$APP_DB_PASSWORD"
done

echo "Base LogiFlow inicializada."
