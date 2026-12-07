# Развёртывание FlameMaps на VPS рядом с FlameBot

Сервер уже подготовлен для FlameBot (`flamebot-discord/docs/DEPLOY.md`): Ubuntu, Docker, Caddy с HTTPS
за Cloudflare, файрвол (открыты только SSH, 80, 443), пользователь `flamebot`. FlameMaps встаёт рядом:

| | FlameBot | FlameMaps |
|---|---|---|
| Папка | `/opt/flamebot/prod` (и `staging`) | `/opt/flamemaps` |
| Порт на 127.0.0.1 | 3000, 3010 (тест: 3001, 3011) | **8080** |
| Адрес | `bots.flamerust.gg` | `maps.flamerust.gg` |
| Данные | тома `flamebot_*` | том `flamemaps_flamemaps-data` |

Сайт лёгкий: карты генерирует сервер Rust на панели Pterodactyl, VPS только управляет им.
Cloudflare Tunnel (профиль `tunnel` в `docker-compose.yml`) здесь не нужен: наружу сайт отдаёт тот же Caddy.

## 1. Код и `.env`

Под root:

```bash
install -d -o flamebot -g flamebot /opt/flamemaps
sudo -iu flamebot
git clone https://github.com/ReDcTiOn/FlameMaps.git /opt/flamemaps
cd /opt/flamemaps
cp .env.example .env && chmod 600 .env
nano .env
```

Что заполнить в `.env`:

| Переменная | Значение |
|---|---|
| `SITE_URL` | `https://maps.flamerust.gg` — сюда Steam возвращает после входа и отсюда сервер на панели скачивает карты с правками |
| `ADMIN_LOGIN_PATH` | свой скрытый адрес входа, например `/gate-` + случайные символы |
| `ADMIN_STEAM_IDS` | SteamID64 админов через запятую |
| `GENERATOR` | `pterodactyl` |
| `PTERODACTYL_URL`, `PTERODACTYL_API_KEY`, `PTERODACTYL_SERVER_ID` | как в локальном `.env` |
| `HTTP_PORT` | `8080` (занят — любой свободный, тогда поменяйте и в Caddyfile) |
| `MAX_UPLOAD_MB` | `100` — больше Cloudflare не пропустит |
| `CLOUDFLARE_TUNNEL_TOKEN` | оставить пустым |

`LEVEL_BASE_URL` оставьте пустым: берётся `SITE_URL`.

**Ключ панели.** Pterodactyl → Account → API Credentials: в «Allowed IPs» ключа должен быть IP VPS.
Удобнее сделать для VPS отдельный ключ, чем расширять ключ с ПК.

## 2. Запуск

```bash
./deploy/update.sh
```

Первая сборка — пара минут. Скрипт ждёт, пока сайт ответит на `127.0.0.1:8080`, иначе показывает лог.

## 3. Домен и Caddy

**Cloudflare → DNS → Add record:** `A`, имя `maps`, IP VPS, сначала **DNS only** (серое облако) — чтобы Caddy
получил сертификат, как для `bots`.

**Caddy:** допишите в `/etc/caddy/Caddyfile` (общий блок `{ servers { trusted_proxies … } }` из FlameBot там уже есть,
поэтому настоящий IP посетителя берётся из `CF-Connecting-IP`):

```caddy
maps.flamerust.gg {
	encode zstd gzip
	reverse_proxy 127.0.0.1:8080 {
		header_up X-Forwarded-For {client_ip}
	}
}
```

```bash
sudo systemctl reload caddy
sudo journalctl -u caddy -f      # ждём «certificate obtained successfully», выход — Ctrl+C
```

Затем в Cloudflare переключите запись `maps` на **Proxied** (оранжевое облако). Режим SSL/TLS **Full (strict)** уже
стоит для всего домена.

**Важно для карт с правками и загруженных карт:** сервер Rust на панели скачивает их с
`https://maps.flamerust.gg/internal/level/…`. Если включены Bot Fight Mode или Under Attack — добавьте в Cloudflare
правило WAF (Security → WAF → Custom rules): `URI Path starts with /internal/level/` → **Skip** (все проверки).
Ссылка защищена секретным токеном задачи, обычным посетителям она не видна.

**Эта же ссылка — для `server.levelurl` ваших игровых серверов** (страница карты показывает готовый конфиг).
По ней карту скачивает и каждый игрок при первом заходе: 40–100 МБ на человека. Чтобы этот трафик отдавал
Cloudflare, а не VPS, включите кэш: **Caching → Cache Rules → Create rule** — `URI Path starts with /internal/level/` →
**Eligible for cache**, Edge TTL — «Use cache-control header if present» (сайт отдаёт `max-age` на год: по одной ссылке
файл никогда не меняется, после «Заново» у карты новая ссылка). Проверка: второй
`curl -sI https://maps.flamerust.gg/internal/level/<токен>.map | grep -i cf-cache-status` должен показать `HIT`.

## 4. Проверка

1. `https://maps.flamerust.gg` — нейтральная заглушка (так и должно быть без входа).
2. `https://maps.flamerust.gg/<ADMIN_LOGIN_PATH>` — вход через Steam, затем каталог карт.
3. Индикатор генератора вверху без красной ошибки (иначе он пишет, что не так: ключ, переменные егга, Oxide, адрес сайта).
4. Сгенерируйте карту с любой правкой (например, «Облегчённая»): пройдут оба прохода.

## 5. Обновления

Правите код на ПК, коммит и push в `main`, затем на сервере:

```bash
sudo -iu flamebot
cd /opt/flamemaps && ./deploy/update.sh
```

Другие режимы: `./deploy/update.sh --restart` (после правки `.env`), `./deploy/update.sh <коммит>` (откат).
Карты, пресеты, свои монументы и ключи входа лежат в томе и переживают пересборку.

**Одна панель — один сервис.** Сервис перед каждой генерацией выключает сервер Rust на панели, если тот запущен.
Если FlameMaps на ПК и на VPS подключены к одному серверу панели, они будут обрывать генерации друг друга.
Пока работает VPS, на ПК держите `GENERATOR=local` или не запускайте генерацию.

## Повседневное

```bash
cd /opt/flamemaps
docker compose ps
docker compose logs -f --tail=100 flamemaps
```

Резервная копия данных (карты, пресеты, ключи входа):

```bash
docker run --rm -v flamemaps_flamemaps-data:/d -v "$PWD":/b alpine tar czf /b/flamemaps-data-$(date +%F).tgz -C /d .
```

Порт 8080 наружу не открывайте: сайт доверяет заголовкам `X-Forwarded-*`, их должен ставить только Caddy.
