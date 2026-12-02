# Telegram Subscriptions Implementation Plan

**Goal:** Allow different Telegram accounts to subscribe without server edits.

**Architecture:** A subscription service owns persisted chat IDs and command behavior. Program polls Telegram and runs the existing reachability check, passing transport and ping delegates to the service.

**Tech Stack:** .NET 9, Telegram.Bot 22.4.4, System.Text.Json.

**Spec:** ../specs/2026-12-02-chat-subscriptions-design.md

## Constraints and review focus

Keep the existing IP and alert cadence. Do not send live messages in tests. Cover duplicate starts, stop/restart, legacy migration, corrupt storage, and failed recipient delivery.

## Steps

- [x] Add a dependency-free console test project linking SubscriptionService.cs. Verify tests fail before implementation.
- [x] Implement persisted subscriptions, current status replies, and isolated broadcast failures in SubscriptionService.cs.
- [x] Update Program.cs to poll commands and broadcast to subscribers, with cancellation and retry handling. Exclude test sources from the application project.
- [x] Document commands, storage and migration in README.md; ignore runtime subscription data.
- [x] Run regression harness, build application, and check the diff.

Execution: inline on `codex/telegram-chat-subscriptions` in the existing checkout, retaining the current package versions. User acceptance of the proposed command behavior authorizes implementation.

Verification ledger: initial regression run failed because the service did not exist; after implementation all initial checks passed. An additional service-level regression distinguished transport cancellation from user shutdown. The pinned Telegram client already wraps HTTP timeouts, but the service now handles either representation. Final result: 11 checks passed; application build passed with zero warnings/errors; git diff --check passed. Independent review found no important issues. No live Telegram messages sent.
