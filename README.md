# TelegramPingBot

In a private chat, the bot shows Ukrainian buttons for current status, today's timeline (`/today`), weekly totals and monthly statistics. The status reply includes the Kyiv time of the fresh ping and any monitoring gap that ended within the last hour. The timeline lists up to 60 recent intervals today. Loss alerts include the time since the last recovery when that entire period was observed during the current run.

Build and run with the .NET 11 SDK. A framework-dependent deployment requires the .NET 11 runtime. When upgrading from .NET 9 with `dotnet run`, copy the existing `subscriptions.json` from the old `net9.0` output directory to the matching `net11.0` directory before starting the bot.

### Як запустити власного бота

1. Створи власного бота командою `/newbot` у Telegram-чаті з `@BotFather` та скопіюй токен.
2. У папці проєкту скопіюй `.env.example` у `.env`: `cp .env.example .env` (PowerShell: `Copy-Item .env.example .env`).
3. У `.env` вкажи токен у `TELEGRAM_BOT_TOKEN` та IP свого пристрою в `MONITOR_IP`. Перевір командою `ping`, що пристрій відповідає з комп’ютера, де працюватиме бот.
4. З тієї ж папки виконай `dotnet run --project TelegramPingBot.csproj`. Відкрий свого бота в Telegram і надішли `/start`.

Бот читає `.env` з робочої папки при запуску. Після зміни файлу перезапусти процес. Для systemd вкажи цю папку в `WorkingDirectory`. Системні змінні мають пріоритет. Для старих інсталяцій без `.env` і без `MONITOR_IP` зберігається попередня адреса `192.168.3.21`. Git ігнорує локальний `.env`.

Keep one instance running per bot token. Command polling requires that the bot has no webhook configured. An unreachable device can indicate a power outage or a network problem.

Open a private chat with the bot from each Telegram account and press **Start** or send `/start`:

- `/start`: subscribe and immediately check current status.
- `/status`: check current status without changing the subscription.
- `/stats`: see the outage count and total downtime for the last 30 days, including any outage still in progress.
- `/week`: see daily downtime over the last seven Kyiv calendar days.
- `/stop`: stop alerts for that chat.

Anyone who can access the bot can subscribe. Telegram subscriptions belong to chats/accounts, not individual phones; phones signed into the same account share the chat. Groups are not supported.

Subscriptions are stored in `subscriptions.json` beside the executable. Keep this file across deployments and ensure the application can write to its directory. On first launch only, an optional `TELEGRAM_CHAT_ID` is imported into the list to preserve the old recipient. After that the saved list is authoritative, including an empty list after everyone unsubscribes. A damaged file causes startup to stop instead of silently losing subscriptions.

Subscribers receive one alert after two consecutive failed checks, timed from the first failure and one recovery alert with the elapsed time on the first successful check. The bot saves one record per outage in `outages.json` beside the executable. Each record contains a UTC start time and an end time that stays empty until recovery. Keep this file across deployments. Monitoring removes completed outages one year after recovery. The `/stats` command covers the most recent 30 days. Daily reports use Kyiv time. Monitoring checkpoints are saved about once a minute in `coverage.json`. Pauses longer than 90 seconds are reported as missing coverage and excluded from observed downtime. After a restart, the beginning of a gap is estimated from the last saved checkpoint. Gap records expire after one year. Gaps before this tracking was installed cannot be reconstructed.

Run the offline regression checks with `dotnet run --project tests/TelegramPingBot.Tests.csproj`. They use temporary storage and simulated message delivery, without contacting Telegram.
