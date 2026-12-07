#!/usr/bin/env bash
# Обновление FlameMaps на VPS: забрать код с GitHub, пересобрать и перезапустить контейнер.
#   ./deploy/update.sh            — последняя версия ветки main
#   ./deploy/update.sh --restart  — без загрузки кода (после правки .env)
#   ./deploy/update.sh e429d52    — откат на конкретный коммит (список: git log --oneline)
# Карты, пресеты, свои монументы и ключи входа лежат в томе flamemaps-data и при пересборке не теряются.
set -euo pipefail
cd "$(dirname "$0")/.."

if [ ! -f .env ]; then
  echo "Нет файла .env: cp .env.example .env, заполните его (docs/DEPLOY.md) и запустите снова." >&2
  exit 1
fi
chmod 600 .env

case "${1:-}" in
  --restart) ;;
  "") git fetch --quiet origin && git checkout --quiet main && git merge --ff-only --quiet origin/main ;;
  *) git fetch --quiet origin && git checkout --quiet --detach "$1" ;;
esac
echo "Версия: $(git log -1 --format='%h %s')"

# Только сайт: туннель Cloudflare (профиль tunnel) здесь не нужен, наружу сайт отдаёт Caddy.
docker compose up -d --build flamemaps

# Ждём, пока сайт ответит на 127.0.0.1.
port="$(grep -E '^HTTP_PORT=' .env | cut -d= -f2 | tr -d '\r' || true)"
port="${port:-8080}"
for _ in $(seq 1 30); do
  if curl -fsS -o /dev/null "http://127.0.0.1:${port}/api/me"; then
    echo "FlameMaps работает: http://127.0.0.1:${port} (наружу — через Caddy)."
    docker image prune -f --filter "until=168h" >/dev/null || true
    exit 0
  fi
  sleep 2
done
echo "Сайт не ответил за минуту. Последние строки лога:" >&2
docker compose logs --tail=60 flamemaps >&2
exit 1
