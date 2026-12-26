#!/usr/bin/env bash
# Prueba de punta a punta contra el stack levantado con docker compose.
# Verifica balanceo, autenticación, alcance por depósito, reparto de trabajos entre réplicas y asistente IA.
set -euo pipefail

BASE="${BASE_URL:-http://localhost:8080}"
pass() { printf '  \033[32m✔\033[0m %s\n' "$1"; }
fail() { printf '  \033[31m✘\033[0m %s\n' "$1"; exit 1; }

echo "Esperando a que la API responda a través de Nginx..."
for i in $(seq 1 100); do
  if curl -fsS "$BASE/api/health" >/dev/null 2>&1; then break; fi
  [ "$i" = 100 ] && fail "la API no quedó saludable"
  sleep 3
done
pass "API saludable"

# 1. Balanceo: varias solicitudes deben repartirse entre réplicas distintas.
#    Se reintenta durante 60 s porque las réplicas terminan de arrancar en momentos distintos.
for i in $(seq 1 20); do
  instances=$(for _ in $(seq 1 15); do
    curl -fsS -D - -o /dev/null "$BASE/api/health" | tr -d '\r' | awk -F': ' 'tolower($1)=="x-instance"{print $2}'
  done | sort -u | wc -l)
  [ "$instances" -ge 3 ] && break
  [ "$i" = 20 ] && { [ "$instances" -ge 2 ] || fail "todas las solicitudes fueron a la misma réplica"; }
  sleep 3
done
pass "Nginx repartió las solicitudes entre $instances réplicas"

# 2. Autenticación
login() {
  curl -fsS -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"username\":\"$1\",\"password\":\"$2\"}" | jq -r .token
}
ADMIN=$(login admin 'Admin#2026')
[ -n "$ADMIN" ] && [ "$ADMIN" != null ] || fail "login de admin"
pass "Login con JWT"

status=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' \
  -d '{"username":"admin","password":"incorrecta"}')
[ "$status" = 401 ] || fail "una contraseña incorrecta devolvió $status"
pass "Credenciales inválidas → 401"

status=$(curl -s -o /dev/null -w '%{http_code}' "$BASE/api/shipments")
[ "$status" = 401 ] || fail "sin token devolvió $status"
pass "Sin token → 401"

# 3. Datos y alcance por depósito (claim "warehouse")
total=$(curl -fsS "$BASE/api/shipments" -H "Authorization: Bearer $ADMIN" | jq .total)
[ "$total" -gt 0 ] || fail "no hay envíos"
pass "Admin ve $total envíos"

OPERATOR=$(login operador 'Operador#2026')
others=$(curl -fsS "$BASE/api/shipments?pageSize=100&warehouse=SUR" -H "Authorization: Bearer $OPERATOR" \
  | jq '[.items[] | select(.warehouse != "NORTE")] | length')
[ "$others" = 0 ] || fail "el operador de NORTE vio envíos de otro depósito"
pass "El operador solo ve su depósito aunque pida otro"

status=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/api/sync" -H "Authorization: Bearer $OPERATOR")
[ "$status" = 403 ] || fail "el operador pudo sincronizar ($status)"
pass "Permiso faltante → 403"

# 4. Cola de trabajos repartida entre réplicas con claims
curl -fsS -X POST "$BASE/api/jobs" -H "Authorization: Bearer $ADMIN" -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: smoke-1' -d '{"type":"eta-recalc","count":40}' >/dev/null
dup=$(curl -fsS -X POST "$BASE/api/jobs" -H "Authorization: Bearer $ADMIN" -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: smoke-1' -d '{"type":"eta-recalc","count":40}' | jq .enqueued)
[ "$dup" = 0 ] || fail "la misma Idempotency-Key creó $dup trabajos nuevos"
pass "Idempotency-Key evita duplicados"

for i in $(seq 1 60); do
  stats=$(curl -fsS "$BASE/api/jobs/stats" -H "Authorization: Bearer $ADMIN")
  open=$(echo "$stats" | jq '[.byStatus[] | select(.status == "PENDING" or .status == "PROCESSING") | .count] | add // 0')
  [ "$open" = 0 ] && break
  [ "$i" = 60 ] && fail "quedaron $open trabajos sin terminar"
  sleep 2
done
workers=$(echo "$stats" | jq '[.byInstance[] | select(.completed > 0)] | length')
completed=$(echo "$stats" | jq '[.byStatus[] | select(.status == "COMPLETED") | .count] | add // 0')
[ "$workers" -ge 2 ] || fail "solo una réplica procesó trabajos"
pass "$completed trabajos completados por $workers réplicas"

# 5. Asistente IA (modo simulado si no hay OPENAI_API_KEY)
chat=$(curl -fsS -X POST "$BASE/api/ai/chat" -H "Authorization: Bearer $ADMIN" -H 'Content-Type: application/json' \
  -d '{"message":"¿Cómo está el envío LF-000001?"}')
echo "$chat" | jq -e '.toolsUsed | index("get_shipment")' >/dev/null || fail "el asistente no usó la herramienta"
conv=$(echo "$chat" | jq -r .conversationId)
messages=$(curl -fsS "$BASE/api/ai/conversations/$conv" -H "Authorization: Bearer $ADMIN" | jq length)
[ "$messages" -ge 3 ] || fail "la conversación no quedó guardada en PostgreSQL"
pass "Asistente: usó get_shipment y guardó $messages mensajes en PostgreSQL"

# 6. Sincronización manual a través de la API interna
curl -fsS -X POST "$BASE/api/sync" -H "Authorization: Bearer $ADMIN" | jq -e '.updated >= 0' >/dev/null \
  || fail "sincronización manual"
pass "Sincronización con la API interna"

# 7. Web en Tomcat
curl -fsS "$BASE/" | grep -q "LogiFlow" || fail "la web no responde"
status=$(curl -s -o /dev/null -w '%{http_code}' "$BASE/bff/dashboard")
[ "$status" = 401 ] || fail "el BFF respondió $status sin sesión"
pass "Web en Tomcat y BFF protegido"

echo
echo "Todas las verificaciones pasaron."
