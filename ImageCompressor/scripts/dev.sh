#!/usr/bin/env bash
#
# Starts the whole local development environment with one command:
# Docker infrastructure, MinIO bucket, database migrations, the API (which also runs the
# compression consumer) and the Vite dev server. Press Ctrl+C to stop the apps.
#
# Usage:
#   ImageCompressor/scripts/dev.sh [options]
#   ImageCompressor/scripts/dev.sh stop       # stop the Docker containers (data is kept)
#
# Options:
#   --worker            compress in a separate ImageCompressor.Worker process
#                       (the API then runs with Worker__Enabled=false)
#   --skip-migrations   do not run `dotnet ef database update`
#   --no-client         do not start the Vite dev server
#   -h, --help          show this help
#
# Output of every app is shown with a [name] prefix and also written to .dev-logs/<name>.log.
# Docker containers keep running after Ctrl+C, so the next start is fast.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
COMPOSE_FILE="$ROOT/ImageCompressor/docker-compose.yml"
LOG_DIR="$ROOT/.dev-logs"
API_URL="http://localhost:5114"
CLIENT_URL="http://localhost:5173"
WAIT_TIMEOUT=120

USE_WORKER=false
RUN_MIGRATIONS=true
RUN_CLIENT=true

log() { printf '\033[1;35m[dev]\033[0m %s\n' "$*"; }
fail() { printf '\033[1;31m[dev] ERROR:\033[0m %s\n' "$*" >&2; exit 1; }
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }
usage() { sed -n '2,/^$/p' "$0" | sed -e 's/^# \{0,1\}//' -e '/^!/d'; }

for arg in "$@"; do
  case "$arg" in
    stop)
      log "Stopping Docker containers (data is kept)..."
      compose stop
      exit 0
      ;;
    --worker) USE_WORKER=true ;;
    --skip-migrations) RUN_MIGRATIONS=false ;;
    --no-client) RUN_CLIENT=false ;;
    -h|--help) usage; exit 0 ;;
    *) usage; fail "unknown argument: $arg" ;;
  esac
done

# ---------- Checks ----------

command -v docker >/dev/null 2>&1 || fail "docker is not installed or not in PATH"
command -v dotnet >/dev/null 2>&1 || fail "dotnet is not installed or not in PATH"
if $RUN_CLIENT; then
  command -v npm >/dev/null 2>&1 || fail "npm is not installed or not in PATH"
fi
if $RUN_MIGRATIONS; then
  (cd "$ROOT" && dotnet ef --version >/dev/null 2>&1) \
    || fail "dotnet-ef is missing: dotnet tool install --global dotnet-ef (or use --skip-migrations)"
fi
docker info >/dev/null 2>&1 || fail "Docker is not running"

port_busy() { lsof -iTCP:"$1" -sTCP:LISTEN >/dev/null 2>&1; }
port_busy 5114 && fail "port 5114 is already in use (is the API already running?)"
if $RUN_CLIENT; then
  port_busy 5173 && fail "port 5173 is already in use (is the Vite dev server already running?)"
fi

# ---------- Infrastructure ----------

log "Starting PostgreSQL, Redis, MinIO and RabbitMQ..."
compose up -d

wait_for() {
  local what="$1"; shift
  local deadline=$((SECONDS + WAIT_TIMEOUT))
  until "$@" >/dev/null 2>&1; do
    (( SECONDS < deadline )) || fail "$what did not become ready within ${WAIT_TIMEOUT}s"
    sleep 1
  done
}

container_healthy() {
  local id
  id="$(compose ps -q "$1")"
  [[ -n "$id" && "$(docker inspect -f '{{.State.Health.Status}}' "$id")" == "healthy" ]]
}

log "Waiting for PostgreSQL..."
wait_for "PostgreSQL" compose exec -T imageCompressorDb pg_isready -q
log "Waiting for RabbitMQ..."
wait_for "RabbitMQ" container_healthy rabbitmq

"$SCRIPT_DIR/minio-init.sh"

if $RUN_MIGRATIONS; then
  log "Applying database migrations..."
  (cd "$ROOT" && dotnet ef database update \
    --project ImageCompressor.EntityFramework --startup-project ImageCompressor) \
    | grep -E "Applying migration|No migrations" | sed 's/^ *//' | sort -u || true
fi

command -v ffmpeg >/dev/null && command -v ffprobe >/dev/null \
  || log "WARNING: ffmpeg is not installed, video compression will fail (brew install ffmpeg)"

# ---------- Build ----------

# Build once up front: the API and the worker share projects, and two parallel `dotnet run`
# builds of the same projects can fight over output files.
log "Building the solution..."
dotnet build "$ROOT/ImageCompressor.sln" -nologo -v q -clp:ErrorsOnly

if $RUN_CLIENT; then
  # Install when node_modules is missing or older than the lock file.
  if [[ ! -f "$ROOT/ClientApp/node_modules/.package-lock.json" \
        || "$ROOT/ClientApp/package-lock.json" -nt "$ROOT/ClientApp/node_modules/.package-lock.json" ]]; then
    log "Installing frontend dependencies..."
    npm --prefix "$ROOT/ClientApp" install --no-audit --no-fund
  fi
fi

# ---------- Apps ----------

mkdir -p "$LOG_DIR"
NAMES=()
PIDS=()

# Each app runs in its own process group (set -m), so stopping it also stops the real app that
# `dotnet run` / `npm run` start as child processes (they do not forward signals) and the log
# pipeline. `set +m` inside keeps the whole pipeline in that one group.
set -m
start_app() {
  local name="$1"; shift
  : > "$LOG_DIR/$name.log"
  { set +m; "$@" 2>&1 | tee -a "$LOG_DIR/$name.log" | awk -v prefix="[$name] " '{ print prefix $0; fflush() }'; } &
  NAMES+=("$name")
  PIDS+=("$!")
}

group_alive() {
  local pid
  for pid in "${PIDS[@]}"; do
    kill -0 -- "-$pid" 2>/dev/null && return 0
  done
  return 1
}

STOPPING=false
cleanup() {
  $STOPPING && return
  STOPPING=true
  trap - INT TERM EXIT
  (( ${#PIDS[@]} )) || return 0
  echo
  log "Stopping apps..."
  local pid deadline=$((SECONDS + 15))
  for pid in "${PIDS[@]}"; do
    kill -TERM -- "-$pid" 2>/dev/null || true
  done
  while group_alive && (( SECONDS < deadline )); do
    sleep 0.2
  done
  if group_alive; then
    log "Some apps did not stop in time, killing them..."
    for pid in "${PIDS[@]}"; do
      kill -KILL -- "-$pid" 2>/dev/null || true
    done
  fi
  wait 2>/dev/null || true
  log "Stopped. Docker containers are still running; stop them with: $0 stop"
}
trap 'cleanup; exit 130' INT
trap 'cleanup; exit 143' TERM
trap cleanup EXIT

cd "$ROOT"
if $USE_WORKER; then
  start_app api env Worker__Enabled=false dotnet run --no-build --project ImageCompressor/ImageCompressor.csproj --launch-profile http
  start_app worker dotnet run --no-build --project ImageCompressor.Worker/ImageCompressor.Worker.csproj
else
  start_app api dotnet run --no-build --project ImageCompressor/ImageCompressor.csproj --launch-profile http
fi
if $RUN_CLIENT; then
  start_app client npm --prefix ClientApp run dev -- --port 5173 --strictPort
fi

app_running() {
  local i
  for i in "${!NAMES[@]}"; do
    if ! kill -0 "${PIDS[$i]}" 2>/dev/null; then
      log "'${NAMES[$i]}' exited, see $LOG_DIR/${NAMES[$i]}.log"
      return 1
    fi
  done
}

log "Waiting for the API..."
deadline=$((SECONDS + WAIT_TIMEOUT))
until [[ "$(curl -s -o /dev/null -w '%{http_code}' "$API_URL/api/auth/me" || true)" == "401" ]]; do
  app_running || exit 1
  (( SECONDS < deadline )) || fail "the API did not start within ${WAIT_TIMEOUT}s, see $LOG_DIR/api.log"
  sleep 1
done

echo
log "Ready:"
$RUN_CLIENT && log "  App       $CLIENT_URL"
log "  API       $API_URL  (Swagger: $API_URL/swagger)"
log "  RabbitMQ  http://localhost:15672  (image_compressor / image_compressor_password)"
log "  MinIO     http://localhost:9001   (minioadmin / minioadmin)"
if $USE_WORKER; then
  log "  Compression runs in the separate worker process."
else
  log "  Compression runs inside the API (use --worker for a separate process)."
fi
log "Press Ctrl+C to stop."
echo

while app_running; do
  sleep 1
done
exit 1
