# Changelog

All notable changes to this plugin are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the plugin follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.5.0] - 2026-12-03

### Added

- A payment taken back by a lost dispute is reported as `GatewayPaymentState.Reversed`. `GetStatusAsync` reads the Checkout Session with the payment's charge and its dispute in one call, and answers `Reversed` (raw status `dispute_lost`) only when Stripe says the dispute status is `lost`; an open dispute, a won one and a warning stay paid.
- The reason a payment failed is sent as `GatewayPaymentStatus.FailureReason`. The documented error and decline codes of the last attempt (for example `insufficient_funds`, `expired_card`, `incorrect_cvc`, `authentication_failure`, `stolen_card`) map to the SDK's `PaymentFailureReason`; a code in no table, or text instead of a code, names no reason. A session still open stays pending, so the payer can try again.
- `IPaymentRefundStatePlugin`. `StartRefundAsync` answers `Completed` for a succeeded refund and `Pending` for one Stripe has not finished, and `GetRefundStateAsync` reads the refund (`failed` and `canceled` are `Failed`). A refund Stripe fails at once is raised as a refusal. The refund id is still the idempotency key.
- Webhook events now reach the host. A verified `charge.dispute.closed`, `refund.failed` or `refund.updated` makes the plugin look up the Checkout Session of the event's payment intent and ask the host to read that order, so a lost dispute and a failed refund are read without waiting for a poll. A payment intent without a session sends no hint, and an id of the wrong shape is never put into a request.
- The `multi_currency` setting (off by default). On, `AcceptsCurrency` takes every currency the plugin offers and a payment or a saved card charge is made in the currency of its invoice, from `PaymentInstruction.Currency` and `StoredChargeInstruction.Currency`. Off keeps one currency per instance.

### Changed

- The plugin is built on `Hostpanel.Sdk` 3.19.0, and `minHostVersion` is 0.12.0. The manifest names the package in `sdkPackageVersion`.
- A refund uses `RefundInstruction.TransactionId` and `RefundInstruction.Currency` when the host sends them, so it makes one call to Stripe instead of two. Without them it reads the session first, as before. The earlier decision not to use `TransactionId` is reversed: with the currency sent by the host the amount no longer depends on the session.
- A read of a Checkout Session expands the payment intent, so its `payment_intent` may be an object; the reader takes the id from either form.

### Not adopted

- Billing Portal. The SDK has no capability that gives a client a link to a gateway's own management page, and the host already lists, defaults and removes saved methods through `IStoredCredentialPlugin`.
- `expires_at` from the invoice due date and `PaymentInstruction.DueAt`. A session can expire at most 24 hours after it is created, so it cannot follow a due date that is days away, and an overdue invoice must stay payable.
- Adaptive pricing. It only shows the payer a converted price and settles in the account currency, so it is not a way to charge an invoice in its own currency; `multi_currency` is.

## [1.4.1] - 2026-11-23

### Changed

- The marketplace cover shows the official Stripe wordmark from the brand page instead of the name set in a plain typeface. The plugin icon was checked against the official app icon and is unchanged, and the README now names the source of both in a Brand assets section.

## [1.4.0] - 2026-11-21

### Added

- A verified Checkout Session event (`checkout.session.completed` for a paid session, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed` and `checkout.session.expired`) now asks the host to read that order at once, through the SDK's `IPluginHostPaymentApi.RequestOrderReadAsync`. The webhook still never settles a payment: the host reads the status through `GetStatusAsync` and records what it answers. A delayed method such as SEPA Direct Debit therefore settles when Stripe says so instead of at the next poll. The hint is sent before the redelivery check, so a retry after a failed attempt still delivers it. A host without that interface is not asked, and an event that carries no session sends no hint.
- SEPA Direct Debit can be saved and charged for renewals. When `payment_method_types` offers it and the instance currency is EUR, Stripe's setup page offers a SEPA bank account beside the card. A saved bank account is listed with `SavedMethodKind.BankAccount`, its last four digits and no brand and no expiry. A charge of it is a PaymentIntent restricted to `sepa_debit`, off session and confirmed, which stays processing for days and is answered `Pending` until the debit settles. `FindChargeAsync` then reports it. A bank account is never charged in a currency other than EUR: such a charge is declined and nothing is posted.
- The Checkout Session carries the invoice lines (`PaymentInstruction.Lines`) as one line item each, so the hosted page and the Stripe invoice are itemised. The lines are used only when every line has a description, a whole quantity of at least one and a price above zero, there are at most 100 of them and together they add up to the amount exactly. Otherwise the session keeps its single line, so the total charged is always the host's amount. With automatic tax every line is priced tax inclusive.

### Changed

- `minHostVersion` is 0.8.0, because the plugin now uses members of `Hostpanel.Sdk` 3.11.0 that an older host does not provide.
- The listing of saved methods makes one call for each storable type, cards and SEPA bank accounts, and joins the answers.
- The words `card`, `sepa_debit` and `bacs_debit` are written once, in one table of payment method types, instead of in three places. The idempotency key of a Checkout Session also covers the lines.

### Not adopted

- BACS Direct Debit stays a one-off payment method. Stripe lists off session payments and SetupIntents as unsupported for it, so it is not saved or charged for renewals.
- `RefundInstruction.TransactionId` is not used. A refund reads the Checkout Session first, because the amount is converted with the currency Stripe charged, which may differ from the one configured now, and reading the payment intent instead would cost the same single call.
- `DueAt` is not used. A Checkout Session can expire at most 24 hours after it was created, so it cannot follow an invoice due date that is days away, and an overdue invoice must still be payable.
- `PayerName`, `PayerPhone`, `BillingCountry` and `ClientTaxId` are not used. Checkout only prefills them on a customer object, which is a different design, and a tax id needs a Stripe tax id type that the SDK does not carry.
- `CallbackBaseUrl` is not used. Stripe webhook endpoints are set for the account in the dashboard, not for each session.

## [1.3.0] - 2026-11-21

### Changed

- The plugin is built on `Hostpanel.Sdk` 3.11.0. Behaviour is unchanged.
- Stripe takes whole integers, and ISK, UGX and the three decimal currencies differ from ISO 4217, so the amount conversion stays in the plugin. There is no minor unit table or decimal text conversion to replace with the SDK's `PluginMoney`.

## [1.2.0] - 2026-11-20

### Added

- Settings for the Checkout Session: `automatic_tax` (Stripe Tax and a Stripe invoice, with the line priced tax inclusive so the amount charged stays the invoice total), `three_d_secure`, `statement_descriptor_suffix` and `payment_method_types` (card, SEPA Direct Debit and BACS Direct Debit for one-off payments). Every setting is optional and blank keeps the behaviour of 1.1.1.
- The payer's e-mail address (`PaymentInstruction.PayerEmail`) prefills the Checkout page when there is no customer and is set as the receipt address of the payment. The payment intent carries the invoice text as its description, so the Stripe dashboard can be matched to the invoice.
- The webhook reads `charge.dispute.created`, `charge.dispute.closed`, `refund.failed`, `refund.updated`, `payment_intent.payment_failed`, `setup_intent.succeeded` and `setup_intent.setup_failed`. They are recorded once and acknowledged, and disputes, failed refunds and failed payments are logged as warnings with their ids.
- `IPluginStatus`: the admin's Test connection reads the account behind the secret key and reports healthy, degraded or unavailable with a fixed sentence.
- `IPaymentReturnPlugin` and the `paymentReturn` capability: the session is read when the payer comes back, so a payment settles on return.

### Changed

- Webhook event markers are written once and atomically with a time to live of seven days, so they expire instead of filling the plugin store's 1000 key quota. A full store, or a host store that cannot expire keys, no longer fails the endpoint: Stripe still gets its `200` and the event is logged.
- The signature header is read with a direct lookup in the call's header map.
- `StripePaymentGateway` hands the payment use cases to `StripeCheckoutService` and keeps one transport for as long as the saved secret key does not change, instead of building a client and a transport on every call.
- The idempotency key of a Checkout Session also covers the payer's e-mail address and the new settings, so changing one never reuses a key with other parameters.

### Removed

- The `publishable_key` setting. Checkout never read it. Saved values of installed plugins are left alone and ignored.

### Fixed

- The README no longer says the plugin does not use `PaymentInstruction.SavePaymentMethod`.

## [1.1.1] - 2026-11-12

### Changed

- Built against `Hostpanel.Sdk` 3.7.0 (it was 3.1.0). The stored credential contract is unchanged in 3.5.0, 3.6.0 and 3.7.0, so the plugin loads on the same hosts as before.
- The transport sends and reads through the SDK's `PluginHttp`: the bounded read of an answer, the deadline and the check of the host an answer came from are no longer written by hand here. A refused or dropped connection, a timeout, an answer that is too large and an answer from another host are still raised as a `StripeApiException` of the same kinds. The sending and the reading of the body each have thirty seconds, where one thirty second deadline once covered both. A redirect answer is never followed and is reported as a refusal; the plugin tests now run the SDK's redirect contract.
- The lookup of a charge by the host's key (`FindChargeAsync`, and the lookup `ChargeAsync` makes before it charges) no longer reads up to 2000 intents and then gives up for good. It reads the customer's newest 100 PaymentIntents from the list, which Stripe answers at once, and when the customer has older intents it makes one search on the customer and the key, so a customer with a very long history can be retried and the lookup is at most two calls. Not found is answered only when the list reached its end or the search found no intent with the key. The lookup still raises a `StripeApiException` (kind `LookupIncomplete`) when the customer has older intents and the key contains a quote or a backslash, or the search holds more matches than it returned. Stripe's search lags behind writes (under a minute normally, up to an hour in an outage) and is not available to businesses in India; the README lists this and the assumption the plugin makes about it.

### Added

- A payment that asks to save the method (`SavePaymentMethod`) and carries the Stripe customer the host got from `EnsureCustomerAsync` (`CustomerRef`) is opened for that customer, with the card kept for later off session use. The saved card lands on the customer that `ChargeAsync` charges. The customer is part of the idempotency key. A payment without the request, or with a reference that is not a Stripe customer id, stays a plain one-off payment. The setup mode flow (`BeginSaveMethodAsync`) is unchanged.

### Fixed

- Error codes that Stripe documents as final refusals of a payment method were raised as unknown instead of being declined: `payment_method_provider_decline`, `payment_method_restricted`, `payment_method_customer_decline`, `expired_payment_method`, `authentication_failure`, `incorrect_address` and `incorrect_postal_code`, and the decline code `incorrect_address`. `payment_method_not_available`, which Stripe documents as passing, is now pending. `authentication_required` and `authentication_not_handled` sent as the decline code of a declined card now send the payer to Stripe's authentication page, like the same words sent as the error code. The tables were checked against Stripe's error code and decline code references, and the README lists the documented codes that stay raised on purpose.

## [1.1.0] - 2026-11-12

### Added

- Stored credentials (`IStoredCredentialPlugin`, listed as the `storedCredentials` capability in `plugin.json`): the host can keep a client's card at Stripe and charge it for renewals without the payer present. Nothing about the existing Checkout payment, refund, cancel or webhook behaviour changes.
- `EnsureCustomerAsync` finds the Stripe customer stored under the host's client reference, or creates it. The reference is kept in the customer's metadata and checked exactly on every search hit, and the create call carries an `Idempotency-Key`, so asking twice answers one customer even while Stripe's search does not show a new customer yet.
- `BeginSaveMethodAsync` and `CompleteSaveMethodAsync` save a card on Stripe's own page: a Checkout Session in setup mode, which creates the SetupIntent for off session use. The mode is `Redirect`, so no front end part is needed and no card number ever passes through the plugin or the host. Completing a session only reads it, so it can be repeated; an abandoned, expired or unknown session answers not saved.
- `ListMethodsAsync`, `SetDefaultMethodAsync` and `RemoveMethodAsync` read and change the cards of a customer live at Stripe. Only a card attached to the customer is ever charged, made the default or detached, so an imported customer id or payment method id (the `cus_` and `pm_` prefixes) is checked for its shape and for being attached to that customer before use.
- `ChargeAsync` charges a saved card with a PaymentIntent confirmed off session. It first looks the host's key up among the customer's intents and answers the intent it finds, because Stripe forgets an `Idempotency-Key` after 24 hours and a late repeat would otherwise charge twice; only when none carries the key does it create one. The key reaches Stripe as the `Idempotency-Key` and is kept in the intent's metadata. A refusal is a `Declined` outcome only for a code Stripe documents as final (`card_declined` with its decline codes, `expired_card`, `incorrect_cvc`, `insufficient_funds` and the other card codes); a failure Stripe documents as passing (`processing_error`, `try_again_later`, `issuer_not_available`, `rate_limit`, `lock_timeout`, `api_error`) is `Pending`; a code in no table, or none, is raised because it is unknown whether the charge was refused. A card that needs the payer to authenticate (`authentication_required`, `authentication_not_handled`) is confirmed again with the payer present, which makes Stripe name its authentication page, and the outcome is `ActionRequired` with that page. A charge is reported as taken only with a positive amount in a currency the plugin offers and the id of the intent that carries the host's key and customer; anything less stays pending with a warning.
- `FindChargeAsync` reads the customer's PaymentIntents (a list, which is read at once, unlike a search) and finds the charge a key made. It answers not found only after reading the list to its end and raises a `StripeApiException` instead (kind `LookupIncomplete`) when the list is longer than it reads or Stripe fails.
- One transport for every Stripe call: the answer is read with the headers first and at most 1 MiB, it must come from `api.stripe.com` over https, a call that takes longer than 30 seconds on the clock ends as a timeout, a broken body is a transport failure, and a 429 or a 5xx is a typed failure (`RateLimited`, `ServerError`). Error types and codes from Stripe are kept only when they are plain machine words, and no failure carries an inner exception.

### Changed

- Built against `Hostpanel.Sdk` 3.1.0, the first published version that carries the stored credential contract (it is unchanged in 3.5.0, 3.6.0 and 3.7.0), which was already the pin.
- `plugin.json` lists `https://hooks.stripe.com` among the external origins, the page Stripe uses to authenticate a payer.

### Fixed

- A session Stripe calls paid is reported as paid only when Stripe states a positive amount in a currency the plugin offers and the session is the one the host asked about. Otherwise the payment stays pending and a warning is logged, so the host never settles an invoice on an amount or currency it cannot check. The charge of a saved card uses the same rule.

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
