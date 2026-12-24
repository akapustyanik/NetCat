# Топология подтверждена (live-разведка 2026-12-16/17, SSH к andrey-server)

## ГЛАВНАЯ НАХОДКА
Серверный тяжёлый трафик **УЖЕ проходит через NetCat на ПК** — через SSH reverse-туннель
в SOCKS-inbound NetCat. Значит ПК-NetCat = **единая точка контроля** и для PC-трафика (TUN),
и для серверного (туннель). Design B реализуем полностью, не трогая сервер и роутер.

## Подтверждённая цепочка (на примере серверной загрузки)
```
aria2c (сервер)
  → серверный sing-box :7890 (mixed inbound "local-proxy")
  → outbound "windows-vless-proxy" → :7891 (http)
  → :7891 = sshd (reverse tunnel)
  → [SSH-соединение ПК→сервер:22]
  → ssh-клиент на ПК → ПК :10808 (sing-box inbound NetCat "local", дефолтный SocksPort)
  → маршрутизация NetCat → VLESS/REALITY outbound → private.catbox.co:443 (VPN)
  → интернет → huggingface.co
```
Факты: `Models.cs:163 _socksPort=10808`; серверный sing-box config: inbound 7890, outbound→7891,
route.final→7891; `:7891` держит sshd (reverse); все SSH-пиры к серверу = 192.168.1.105 (ПК).

## Управление туннелем (ВНЕ репо NetCat)
- Хост-процесс: `UbuntuSshProxyHost.exe` @ `C:\Users\akap\AppData\Local\ComfyUIProxyTunnel\`
- Scheduled task: `NetCat-Ubuntu-Reverse-SSH` (Running) — супервизия/перезапуск
- Флаги ssh: `-NT -o BatchMode=yes -o ExitOnForwardFailure=yes -o ServerAliveInterval=15 -o ServerAliveCountMax=3 -i netcat_ubuntu_ed25519`
- Туннель устойчив (супервизится), но это **внешняя зависимость** для шейпинга серверного трафика.

## Сервер (andrey-server, 192.168.1.204)
- Ubuntu 24.04.5 LTS, load ~23, sudo NOPASSWD=yes, eno1 192.168.1.204/24
- **Два параллельных прокси-стека**: sing-box (systemd, :7890→:7891→туннель→ПК) и xray
  (:10808 socks/:10809 http, outbound VLESS/REALITY→private.catbox.co + freedom). aria2c использует
  sing-box-стек (→туннель→ПК), НЕ xray напрямую.
- AI-стек: strata/Qwen4-35B (65 GB RAM, 1380% CPU), ComfyUI×3 (:8188/:8189/:8191), ollama
  (command-r 18GB, gpt-oss:20b), open-webui (:3000/:8080), sdnext (:7860), llama-swap (:18080), searxng
- eno1: RX 190 GB / TX 6.6 GB (качающая машина); Tailscale (ПК↔сервер в tailnet)

## Текущая «тяжёлая модель»
- aria2c → huggingface.co, DeepSeek-V4.1-Flash-1214-Maya GGUF (5 частей ~200 GB, часть 4 = 80 GB)
- Уже ограничен: `--max-overall-download-limit=8M` (8 MB/s = 64 Mbit/s), `--split=16`
- В момент разведки — **idle** (eno1 RX ~3 KB/s): загрузка идёт bursts между частями

## Следствия для дизайна фичи приоритизации
1. **Единая точка контроля подтверждена** — Design B (pacing-релей + token-bucket + контур) целиком
   на ПК-NetCat; сервер и роутер не трогаются.
2. **Классификация — по домену, не по процессу** — серверный трафик входит через SOCKS :10808 и выглядит
   как «от ssh-клиента»; process-правила не отличат серверную загрузку от PC-приложений. Доменные правила
   (huggingface.co=фон, youtube.com=приоритет) работают для всего трафика. Process-классификация полезна
   только для PC-native (TUN) трафика.
3. **Узкое место** — общее: ПК WAN RX + VPN-сервер (private.catbox.co) + CPU NetCat. Контур должен
   измерять эффективную ёмкость (где бы узкое место ни было), а не предполагать WAN.
4. **Туннель = внешняя зависимость** — шейпинг серверного трафика работает только пока туннель поднят.
   Нужна graceful degradation (туннель лёг → серверный шейпинг moot, PC-шейпинг работает). Туннель не
   ломать (он супервизится, вне репо).
5. **aria2c уже каpn 8M** — если подвисания остались, узкое место ниже 64 Mbit/s (WAN или VPN) либо
   bufferbloat от 16 параллельных соединений. Контур сглаживает bursts независимо от этого.

## Открытые вопросы юзеру
- Скорость WAN/канала (down/up Mbit/s)? — для дефолтного сайзинга (контур меряет адаптивно в любом случае).
- private.catbox.co — свой VPN или сервис? примерная скорость?
- v1: пресеты разрешений YouTube (720p/1080p/1440p) — простой dropdown (подставляет поле порога) или v2?