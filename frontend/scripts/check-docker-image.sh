#!/usr/bin/env bash
# Verifica a imagem do frontend (Requisitos 16.4, 16.10, 16.16 e 16.17).
#
# 1. docker build com --build-arg VITE_FIREBASE_API_KEY fictício. O valor não pode aparecer
#    em nenhum arquivo de /app/dist, nem nos metadados da imagem.
# 2. env.sh: uma variável VITE_* fora da whitelist, definida no ambiente, não entra em
#    /env-config.js. DB_PASSWORD também não entra.
# 3. Contêiner com --read-only e --tmpfs /tmp: /env-config.js responde com
#    Cache-Control: no-store e contém só a variável da whitelist.
#
# Uso, com Docker e curl disponíveis (Git Bash no Windows ou Linux):
#   bash frontend/scripts/check-docker-image.sh
#
# Os valores de teste são fictícios e não são impressos. A saída traz só contagens, nomes de
# arquivo e nomes de variável. Imagem, contêineres e pasta temporária são removidos ao final.
# Saída 0 quando todas as checagens passam; 1 quando alguma falha; 2 em erro de uso.

set -u
# Git Bash no Windows converteria /app e /tmp em caminhos locais. Desliga a conversão.
export MSYS_NO_PATHCONV=1

FRONTEND_DIR="$(cd "$(dirname "$0")/.." && pwd)"
RUN_PORT="${CHECK_PORT:-3399}"
RUN_ID="$(date +%s)$$"
IMAGE="l2sledger-frontend-check:${RUN_ID}"
RUN_CONTAINER="l2s-check-run-${RUN_ID}"
COPY_CONTAINER="l2s-check-copy-${RUN_ID}"
TMP_DIR="$(mktemp -d)"
FAILURES=0

# Valores fictícios. A chave segue o formato AIza + 35 caracteres.
FAKE_KEY="AIzaFAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE123"
FAKE_UNLISTED="L2S_FAKE_UNLISTED_VALUE_19_3"
FAKE_DB_PASSWORD="L2S_FAKE_DB_PASSWORD_19_3"
WHITELISTED_NAME="VITE_API_BASE_URL"
WHITELISTED_VALUE="/api/v1-fake-19-3"

if ! command -v docker >/dev/null 2>&1 || ! command -v curl >/dev/null 2>&1; then
  echo "Erro: docker e curl são necessários."
  rm -rf "$TMP_DIR"
  exit 2
fi

cleanup() {
  docker rm -f "$RUN_CONTAINER" "$COPY_CONTAINER" >/dev/null 2>&1
  docker rmi -f "$IMAGE" >/dev/null 2>&1
  rm -rf "$TMP_DIR"
}
trap cleanup EXIT

pass() { echo "PASS $1"; }
fail() { echo "FAIL $1"; FAILURES=$((FAILURES + 1)); }

# check_status <nome> <código de saída>
check_status() {
  if [ "$2" -eq 0 ]; then pass "$1 (exit 0)"; else fail "$1 (exit $2)"; fi
}

# check_count <nome> <valor obtido> <valor esperado>
check_count() {
  if [ "$2" = "$3" ]; then
    pass "$1: $2 (esperado $3)"
  else
    fail "$1: $2 (esperado $3)"
  fi
}

cd "$FRONTEND_DIR" || exit 2

echo "== 1. Build com --build-arg VITE_FIREBASE_API_KEY fictício"
docker build --build-arg "VITE_FIREBASE_API_KEY=$FAKE_KEY" -t "$IMAGE" . > "$TMP_DIR/build.log" 2>&1
check_status "docker build" $?

echo "== 2. Valor do build-arg em /app/dist e nos metadados da imagem"
docker create --name "$COPY_CONTAINER" "$IMAGE" >/dev/null 2>&1
check_status "docker create" $?
# docker cp para um diretório do Windows falha em links simbólicos: dist/env-config.js aponta
# para /tmp. Por isso o conteúdo de /app/dist é gravado como tar (docker cp ... -) e varrido.
docker cp "$COPY_CONTAINER:/app/dist" - > "$TMP_DIR/dist.tar" 2> "$TMP_DIR/cp.err"
check_status "docker cp /app/dist -" $?
DIST_ENTRIES=$(tar -tf "$TMP_DIR/dist.tar" 2>/dev/null | wc -l | tr -d ' ')
if [ "$DIST_ENTRIES" -gt 0 ]; then pass "entradas copiadas de /app/dist: $DIST_ENTRIES"; else fail "entradas copiadas de /app/dist: 0"; fi
# Controle positivo: a varredura precisa achar um texto que existe no bundle.
check_count "controle positivo (window.__ENV__ no bundle) >= 1" \
  "$(( $(grep -aF -c -- "window.__ENV__" "$TMP_DIR/dist.tar" || true) > 0 ? 1 : 0 ))" "1"
check_count "ocorrências do valor do build-arg em /app/dist" \
  "$(grep -aF -c -- "$FAKE_KEY" "$TMP_DIR/dist.tar" || true)" "0"
check_count "ocorrências do padrão AIza em /app/dist" \
  "$(grep -aE -c 'AIza[0-9A-Za-z_-]{35}' "$TMP_DIR/dist.tar" || true)" "0"
check_count "ocorrências do valor em docker image inspect" \
  "$(docker image inspect "$IMAGE" 2>/dev/null | grep -cF -- "$FAKE_KEY" || true)" "0"
check_count "ocorrências do valor em docker history" \
  "$(docker history --no-trunc "$IMAGE" 2>/dev/null | grep -cF -- "$FAKE_KEY" || true)" "0"

echo "== 3. env.sh exporta só a whitelist (docker run --entrypoint sh)"
docker run --rm \
  -e "VITE_SENTINEL_UNLISTED=$FAKE_UNLISTED" \
  -e "$WHITELISTED_NAME=$WHITELISTED_VALUE" \
  -e "DB_PASSWORD=$FAKE_DB_PASSWORD" \
  --entrypoint sh "$IMAGE" -c './env.sh cat /tmp/env-config.js' > "$TMP_DIR/env-sh.js" 2>&1
check_status "env.sh gera /tmp/env-config.js" $?
check_count "VITE_SENTINEL_UNLISTED em env-config.js" "$(grep -cF -- "$FAKE_UNLISTED" "$TMP_DIR/env-sh.js" || true)" "0"
check_count "DB_PASSWORD em env-config.js" "$(grep -cF -- "$FAKE_DB_PASSWORD" "$TMP_DIR/env-sh.js" || true)" "0"
check_count "$WHITELISTED_NAME em env-config.js" "$(grep -cF -- "$WHITELISTED_VALUE" "$TMP_DIR/env-sh.js" || true)" "1"

echo "== 4. Contêiner com --read-only --tmpfs /tmp e variáveis de runtime"
docker run -d --name "$RUN_CONTAINER" --read-only --tmpfs /tmp -p "$RUN_PORT:3000" \
  -e "$WHITELISTED_NAME=$WHITELISTED_VALUE" \
  -e "VITE_SENTINEL_UNLISTED=$FAKE_UNLISTED" \
  -e "DB_PASSWORD=$FAKE_DB_PASSWORD" \
  "$IMAGE" >/dev/null 2>&1
check_status "docker run --read-only --tmpfs /tmp -p $RUN_PORT:3000" $?

READY=0
for _ in $(seq 1 60); do
  CODE=$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$RUN_PORT/" || true)
  if [ "$CODE" = "200" ]; then READY=1; break; fi
  sleep 1
done
if [ "$READY" -eq 1 ]; then pass "contêiner responde HTTP 200 em /"; else fail "contêiner não respondeu HTTP 200 em 60 s"; fi

echo "== 5. Cabeçalhos de /env-config.js"
curl -sI "http://localhost:$RUN_PORT/env-config.js" > "$TMP_DIR/headers.txt" 2>&1
check_status "curl -I /env-config.js" $?
grep -i '^cache-control' "$TMP_DIR/headers.txt" | tr -d '\r'
grep -qi '^cache-control: no-store' "$TMP_DIR/headers.txt"
check_status "Cache-Control: no-store em /env-config.js" $?

echo "== 6. Conteúdo de /env-config.js no contêiner"
curl -s "http://localhost:$RUN_PORT/env-config.js" > "$TMP_DIR/runtime-env-config.js"
check_status "curl /env-config.js" $?
KEYS=$(grep -o '"VITE_[A-Z0-9_]*"' "$TMP_DIR/runtime-env-config.js" | sort -u | tr -d '"' | xargs)
check_count "nomes VITE_* em /env-config.js" "$KEYS" "$WHITELISTED_NAME"
check_count "VITE_SENTINEL_UNLISTED em /env-config.js" "$(grep -cF -- "$FAKE_UNLISTED" "$TMP_DIR/runtime-env-config.js" || true)" "0"
check_count "DB_PASSWORD em /env-config.js" "$(grep -cF -- "$FAKE_DB_PASSWORD" "$TMP_DIR/runtime-env-config.js" || true)" "0"
check_count "$WHITELISTED_NAME em /env-config.js" "$(grep -cF -- "$WHITELISTED_VALUE" "$TMP_DIR/runtime-env-config.js" || true)" "1"

echo "== 7. Limpeza"
cleanup
trap - EXIT
LEFT_CONTAINERS=$(docker ps -a -q --filter "name=l2s-check-" | wc -l | tr -d ' ')
LEFT_IMAGE=$(docker image inspect "$IMAGE" >/dev/null 2>&1 && echo 1 || echo 0)
LEFT_TMP=$([ -d "$TMP_DIR" ] && echo 1 || echo 0)
check_count "contêineres l2s-check- restantes" "$LEFT_CONTAINERS" "0"
check_count "imagem de teste restante" "$LEFT_IMAGE" "0"
check_count "pasta temporária restante" "$LEFT_TMP" "0"

echo
if [ "$FAILURES" -eq 0 ]; then
  echo "RESULTADO: todas as checagens passaram."
  exit 0
fi
echo "RESULTADO: $FAILURES checagem(ns) falharam."
exit 1
