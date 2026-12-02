# Telegram chat subscriptions

Replace the single recipient with chats registered through `/start`. Anyone who can access the bot may subscribe. `/start` saves the chat and reports current reachability; `/stop` removes it; `/status` checks reachability without subscribing. Save chat IDs locally across restarts. Continue monitoring the existing house IP every five seconds and sending unreachable alerts as before.

## Approaches

The user accepted self-service Telegram subscriptions. A manually edited recipient list would still require server configuration for each account. A password gate was offered but not requested; open registration is the stated implementation assumption.

Use the existing .NET and Telegram.Bot dependencies, long polling, and an atomically replaced JSON file. Seed the old TELEGRAM_CHAT_ID only when creating the file, so existing recipients keep alerts and `/stop` remains effective after restarts. Failed delivery to one chat must not prevent delivery to others. No live Telegram messages during verification.
