# Changelog

All notable changes to this plugin are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the plugin follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.3] - 2026-11-11

### Fixed

- A session Stripe calls paid is reported as paid only when Stripe states a positive amount in a currency the plugin offers and the session is the one the host asked about. Otherwise the payment stays pending and a warning is logged, so the host never settles an invoice on an amount or currency it cannot check.

## [1.0.2] - 2026-11-11

### Added

- Marketplace listing: three screenshots (a branded hero with the official logo, the settings screen and the invoice payment screen) in `screenshots/`, shipped in the package next to the cover. The editable sources are in `design/`. Only generic example data is shown.
- The manifest is complete for the marketplace: `minHostVersion` 0.4.0 (the host range), `permissions` (an empty list: the plugin needs no process, raw socket, reflection emit, native or file system access), `license` (AGPL-3.0), `documentationUrl` and `supportUrl`. `ReleaseMetadataTests` pins these members.
- `CHANGELOG.md` is shipped inside the signed package, so the marketplace reads the release notes of each version from its `## [x.y.z]` section. The release workflow stops when the tagged version has no such section of at least 10 characters, and `ReleaseMetadataTests` checks the same in the tests.

## [1.0.1] - 2026-11-08

### Changed

- The plugin icon is now the official Stripe mark published on stripe.com instead of a single colour glyph.
- Built on `Hostpanel.Sdk` 3.0.0 (the package was `Innovayse.SDK`): the package pin, the usings and the docs follow the rename. A plugin built on this does not load on a host that ships SDK 2.x.

### Added

- The release workflow uploads the signed package to the plugin marketplace after the GitHub release, under the official publisher. It needs the `HOSTPANEL_PLUGINS_API_KEY` environment secret and the `HOSTPANEL_PLUGINS_API_URL` variable (organization or repository level, an `innovayse.com` https origin with no path, port or user info) and refuses to run without them. A re-run reuses the existing release and uploads its signed zip, treats an already published version as success only when the sha256 matches, and a manual run with a tag input retries just the upload.
- Marketplace listing: `tags` in `plugin.json` (payments, cards, checkout, refunds, stripe) and a cover image. The cover is `screenshots/stripe-cover.webp`, which the package carries in its `screenshots` folder so the marketplace shows it; its editable source is `design/stripe-cover.svg`. The package check and the release staging now include it, and `PluginListingTests` pins the tags and the image.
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
