# Podman: что сделано, что осталось

Обновлено: 2026-11-30. Ветка `feature/podman-readiness` (от `main` @ `e482baa`).
Удалить этот файл, когда чек-лист ниже закрыт, и убрать ссылки на него из `README.md` и
`CLAUDE.md`.

## Главное

Всё написано и проверено **по коду и маленькими стендами**, но **стек ни разу не
запускался**: на машине, где велась работа (WSL), нет ни podman, ни docker. Первый
реальный `podman-compose up -d --build` — это и есть следующий шаг; чек-лист — в
разделе «Проверить при первом запуске».

Ветка локальная. Перед переходом на другую машину её надо запушить:
`git push -u origin feature/podman-readiness`.

## Что сделано (коммиты ветки)

| Коммит | Что | Как проверено |
|---|---|---|
| `89e16f2` | `.containerignore`; `infra/.env` и `cardata/` в `.gitignore` | `git check-ignore`; эмулятор правил dockerignore на реальном дереве: в контекст попадают только `src/`, `infra/` и корневые файлы сборки, всё нужное для `dotnet publish` на месте, `bin/obj/.git/*.db/.env` не просачиваются. Настоящим `podman build` не проверялось. |
| `c8d8152` | Ключи Data Protection в томе (`DataProtection__KeysPath=/app/data/keys` в образе, `DataProtectionExtensions.cs`) | Реальный файл собран отдельным стендом под правилами репозитория (TreatWarningsAsErrors, `.editorconfig`): новый провайдер на том же каталоге расшифровывает чужой шифртекст, кольцо по умолчанию — нет, недоступный путь падает на старте. **Полный `HomeGuard.Api` не собирался** (см. ниже). |
| `b330285` | Caddy (`infra/Caddyfile`, сервис `caddy`), HTTPS-origin, `ASPNETCORE_FORWARDEDHEADERS_ENABLED`, `profiles: ["euda"]` для ingestor, один origin в `appsettings.json`, `.env.example` с hostname | YAML разобран, переменные compose сверены с `.env.example`, слияние `Fido2:Origins` проверено на старом и новом файле (раньше в production оставалось 2 origin, теперь 1). `Caddyfile` не валидировался (нет `caddy`). |
| последний | README (§5, §6, структура, iCal), этот файл, `CLAUDE.md` | — |

## Проверить при первом запуске (на целевой машине)

- [ ] `podman-compose --version`; профили (`profiles:`) старыми версиями игнорируются —
      тогда ingestor стартует всегда (тогда нужна версия новее, ~1.0.6+; цифру не проверял).
- [ ] `podman-compose` подхватывает `infra/.env` при запуске из `infra/` (подстановка `${…}`).
- [ ] Образ собирается: `.containerignore` отработал, restore/publish не спотыкаются.
      Заодно: `global.json` требует SDK ≥ 10.0.400, а в `Containerfile` плавающий `sdk:10.0`.
- [ ] Поднялись `homeguard-caddy` и `homeguard`; `homeguard-euda-ingestor` — **нет**.
- [ ] Имя из `SERVER_DOMAIN` резолвится на сервер с телефона; порты 80/443 доступны
      (rootless: `net.ipv4.ip_unprivileged_port_start=80`, см. README).
- [ ] Корневой сертификат Caddy установлен на iOS и Android, `https://<имя>` открывается
      без предупреждения.
- [ ] Регистрация passkey и вход с телефона. Кука `hg_session` с флагом `Secure`
      (проверяет `ASPNETCORE_FORWARDEDHEADERS_ENABLED`).
- [ ] **Сессия переживает пересоздание:** войти → `podman-compose up -d --build --force-recreate`
      → обновить страницу, входить заново не нужно. В `podman exec homeguard ls /app/data/keys`
      лежит `key-*.xml`.
- [ ] PWA: установка, service worker. Web Push (iOS ≥ 16.4 только после «Добавить на
      экран «Домой»»).
- [ ] iCal по `http://<сервер>:8080/api/calendar/feed.ics` отдаётся подписчикам.
- [ ] Перезагрузка сервера: контейнеры поднимаются сами (README, «Start on boot»).
      Если нет — `unless-stopped` → `always` или Quadlet.
- [ ] `podman-compose --profile euda up -d` поднимает ingestor (после заполнения `EUDA_*`).

## Что осталось сделать

- [ ] **Healthcheck.** Нет health-эндпоинта (в коде нет `/health*`), в `aspnet`-образе
      нет `curl`. Идея: анонимный `/healthz` + `healthcheck` в compose через bash
      `/dev/tcp`; `depends_on` сейчас задаёт только порядок старта. Директива
      `HEALTHCHECK` в Containerfile podman игнорирует при OCI-формате образа.
- [ ] **Пин базовых образов:** `sdk:10.0`, `aspnet:10.0`, `caddy:2`, `python:3.12-alpine`
      плавающие. Закрепить тег или digest.
- [ ] **Короткие имена образов в `tools/euda-ingestor/Containerfile`:**
      `FROM python:3.12-alpine` → `docker.io/library/python:3.12-alpine`. Podman с
      `short-name-mode = enforcing` в неинтерактивном режиме может отказаться. Касается
      только профиля `euda`, поэтому я файл не трогал (там же ваши незакоммиченные правки).
- [ ] **Web Push с пустыми VAPID-ключами не проверял.** Compose передаёт пустую строку
      и тем перекрывает заглушки `REPLACE_WITH_…` из `appsettings.json`;
      `WebPushNotificationSender` (строка ~119) при отправке получит пустые ключи.
- [ ] **Полная сборка `HomeGuard.Api` и тесты** на нормальной машине. Здесь не запускал:
      по заметкам прежних сессий Api тянет WASM-цели Client, а в WSL для этого нужен кэш
      WASM-паков и обходы песочницы (сегодня не перепроверял). Правка `Program.cs` — один
      вызов `AddHomeGuardDataProtection` (файл с самим расширением собран отдельно), но
      `dotnet build` всего Api её не видел.
- [ ] **Бэкап:** стратегии нет. SQLite в WAL-режиме — копировать файл «на ходу» нельзя;
      ключи Data Protection лежат в том же томе (`keys/`, без шифрования на диске).
- [ ] По желанию: предупреждение в `StartupValidator`, если `DOTNET_RUNNING_IN_CONTAINER`
      есть, а `DataProtection:KeysPath` не задан.
- [ ] README §6 (ручной деплой без Podman) я не переписывал, только добавил
      предупреждение про secure context.

## Решения, которые я принял за вас (легко откатить)

1. **Порт 8080 остался опубликованным**, потому что iCal-фид анонимный и на него могут
   быть подписаны NextCloud/Family Wall по `http://…:8080`. Закрыть:
   `"127.0.0.1:8080:8080"`. Заодно это уберёт доверие к `X-Forwarded-*` от всей сети
   (`ASPNETCORE_FORWARDEDHEADERS_ENABLED` очищает список доверенных прокси).
2. **`tls internal`** — Caddy подписывает сертификат своим CA, его корень нужно один раз
   поставить на каждое устройство. Альтернативы (Tailscale `tailscale cert`, mkcert,
   свой домен) описаны комментарием в `Caddyfile`.
3. **`SERVER_DOMAIN=homeguard.lan`** в `.env.example` — просто пример, выберите своё имя.
4. **`cardata/`** (выгрузка VW EU Data Act, VIN в имени файла, 11,8 МБ) добавлена в
   `.gitignore` и `.containerignore`. Если хотели хранить в репозитории — уберите строку.
5. Убрал устаревший ключ `version:` из compose.

## Открытый вопрос: уже существующий деплой

`CLAUDE.md` говорит «Deployed on a home Linux server». Если на сервере уже есть
зарегистрированные passkeys, привязанные к старому `SERVER_DOMAIN` (IP), то после
перехода на hostname они перестанут подходить: RP ID зашит в ключ. Я **не смотрел**
`AuthEndpoints.cs` на предмет пути восстановления доступа (первый зарегистрированный
пользователь = владелец; что будет с новым RP ID и тем же пользователем — не знаю).
Перед миграцией: бэкап тома `homeguard-data` и выяснить это.

## Замечено по пути, к Podman не относится

- В рабочем дереве есть **ваши незакоммиченные правки**: `tools/euda-ingestor/README.md`,
  `euda_ingestor.py` и отслеживаемый `__pycache__/euda_ingestor.cpython-312.pyc`. Я их
  не трогал и не коммитил. `.pyc` стоит убрать из индекса (`git rm --cached`) и добавить
  `__pycache__/` в `.gitignore` (в `.containerignore` уже есть).
- iCal-фид (`/api/calendar/feed.ics`) отдаётся **без аутентификации** любому в сети;
  комментарий в `MiscEndpoints.cs:187-188` предлагает секретный токен, он не реализован.
- `Directory.Build.props` сохранён не в UTF-8 (символ © в Windows-1252). Git и сборка
  это переносят, но Edit/Write-инструменты ассистента такой файл править откажутся.
