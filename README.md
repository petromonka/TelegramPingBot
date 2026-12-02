# TelegramPingBot

Monitors the house device at `192.168.3.21` and alerts subscribed Telegram accounts when it cannot be pinged. An unreachable device can indicate a power outage or a network problem.

Set `TELEGRAM_BOT_TOKEN` and run `dotnet run --project TelegramPingBot.csproj` on a computer that can reach that address. Keep one instance running per bot token; command polling requires that the bot has no webhook configured.

Open a private chat with the bot from each Telegram account and press **Start** or send `/start`:

- `/start`: subscribe and immediately check current status.
- `/status`: check current status without changing the subscription.
- `/stop`: stop alerts for that chat.

Anyone who can access the bot can subscribe. Telegram subscriptions belong to chats/accounts, not individual phones; phones signed into the same account share the chat. Groups are not supported.

Subscriptions are stored in `subscriptions.json` beside the executable. Keep this file across deployments and ensure the application can write to its directory. On first launch only, an optional `TELEGRAM_CHAT_ID` is imported into the list to preserve the old recipient. After that the saved list is authoritative, including an empty list after everyone unsubscribes. A damaged file causes startup to stop instead of silently losing subscriptions.

The existing behavior of repeating unreachable alerts approximately every five seconds is retained; this change does not introduce recovery alerts. Commands and message delivery can delay checks.

Run the offline regression checks with `dotnet run --project tests/TelegramPingBot.Tests.csproj`. They use temporary storage and simulated message delivery, without contacting Telegram.
