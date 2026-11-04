# Changelog

All notable changes to this plugin are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the plugin follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed

- Built on `Hostpanel.Sdk` 3.0.0 (the package was `Innovayse.SDK`): the package pin, the usings and the docs follow the rename. A plugin built on this does not load on a host that ships SDK 2.x.

### Added

- `RefundAsync(RefundInstruction)`: the host's `RefundId` is sent to Stripe as the `Idempotency-Key`, so a retried refund cannot refund twice.
- `IPaymentCancelPlugin`: an open Checkout Session is expired; an expired one answers `AlreadyCancelled`, a completed one `NotCancellable`.
- The webhook is received through `IPluginEndpoints` on the callback route `/api/plugins/stripe/callback/webhook` (`api.callbacks` and the `endpoints` capability in `plugin.json`): signature check over the raw body, redelivery dropped, plain text `200` or `400`.
- A commented local source line in `nuget.config` for development against an unreleased SDK build.

## [1.0.0]

First release as a separate plugin, moved out of the Hostpanel host.

### Added

- Payments through Stripe Checkout, status reads and refunds, built on `Innovayse.SDK` 2.0.0.
- Manifest version 2 with typed settings (secret key and webhook secret as secrets), English, Russian and Armenian texts.
- Webhook signature verification and event reading, ready for a host route.
- A signed release workflow with the key held in a protected environment.
