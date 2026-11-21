# Hostpanel Stripe plugin

[Hostpanel](https://github.com/innovayse/hostpanel) |
[Documentation](https://hostpanel.innovayse.com/docs/) |
[Payment gateway guide](https://hostpanel.innovayse.com/docs/payments/gateways) |
[Stripe on the plugin marketplace](https://plugins-hostpanel.innovayse.com/plugins/stripe) |
[Discord](https://discord.gg/NfqTkyTgD)

**Where to get it.** This plugin has its own page on the [plugin marketplace](https://plugins-hostpanel.innovayse.com/plugins/stripe). **Configuration.** The settings are listed below. For how payment gateways are set up and how online payments are confirmed, see the [payment gateway guide](https://hostpanel.innovayse.com/docs/payments/gateways) in the Hostpanel documentation.

Published by Innovayse. Card payments through [Stripe Checkout](https://docs.stripe.com/payments/checkout) for [Hostpanel](https://github.com/innovayse/hostpanel), as an installable payment plugin. It is built only against the published [`Hostpanel.Sdk`](https://www.nuget.org/packages/Hostpanel.Sdk) package (pinned to 3.11.0) and does not reference the host.

## What it does

| Capability | How |
|---|---|
| Payment | `CreatePaymentAsync` opens a Checkout Session and returns Stripe's hosted page as the redirect. The session id is the gateway order id. |
| Status | `GetStatusAsync` reads the session. `paid` is paid, an `expired` session is declined, a session Stripe does not know is declined, anything else stays pending. The reported amount and currency let the host refuse a mismatch. A paid session without a positive amount, a currency the plugin offers or the id the host asked for stays pending with a warning. |
| Refund | `RefundAsync(RefundInstruction)` finds the payment intent of the paid session and refunds it, fully or in part, passing the host's `RefundId` to Stripe as the `Idempotency-Key` (`refund-<RefundId>`), so a retried refund answers the first one instead of refunding twice. The amount is converted with the currency Stripe charged in. |
| Cancel | `CancelPaymentAsync` expires an open Checkout Session so the payer can no longer pay through it. An already expired session answers `AlreadyCancelled`; a completed or paid one, or one Stripe does not know, answers `NotCancellable` (a refund is the way back). |
| Stored credentials | `IStoredCredentialPlugin`: customers, cards saved on Stripe's page, listing, default and removal, and off session charges with typed outcomes and an idempotent lookup. See Stored credentials below. |
| Webhooks | The plugin receives Stripe's webhook through the host's callback route, verifies the `Stripe-Signature` header (HMAC-SHA256, constant-time compare, five minute tolerance) over the raw body, drops a redelivery and answers `200` or `400` as plain text. See Webhooks below. |
| Return | `CompleteAsync` (`IPaymentReturnPlugin`, the `paymentReturn` capability) reads the session when the payer comes back, so a payment settles on return without waiting for the next poll. A Checkout Session needs nothing from the browser, so the return parameters are never read. |
| Connection check | `IPluginStatus` reads the account behind the key (`GET /v1/account`) for the admin's Test connection: healthy when the account takes payments and a webhook secret is saved, degraded when either is missing, unavailable when Stripe refuses the key or cannot be reached. |

## Install

1. Download `stripe-<version>.zip` and its `.sha256` file from the plugin page on the [plugin marketplace](https://plugins-hostpanel.innovayse.com/plugins/stripe). The signing key id and its public key are published with the download. Check the download first: `sha256sum -c stripe-<version>.zip.sha256`.
2. Make the server trust that key. Add the public key under `PluginSigning:OperatorKeys`, for example with environment variables, then restart:

   ```text
   PluginSigning__OperatorKeys__0__KeyId=<key id published with the download>
   PluginSigning__OperatorKeys__0__PublicKey=<public key published with the download>
   ```

3. In the admin panel open **Plugins**, upload the zip, then restart the server from the banner. Without the key the package is refused as unsigned or signed with an unknown key.
4. Open **Integrations**, find Stripe, fill in the settings and enable it.

### Settings

| Key | Type | Required | Meaning |
|---|---|---|---|
| `secret_key` | secret | yes | Secret (`sk_`) or restricted (`rk_`) API key. A publishable key is refused. |
| `webhook_secret` | secret | no | The `whsec_` signing secret of the webhook endpoint. |
| `currency` | select | no | ISO 4217 alpha code invoices are charged in. Defaults to USD. One currency per plugin instance. |
| `automatic_tax` | boolean | no | Off by default. When on, Stripe Tax works out the tax of each payment and Stripe creates an invoice, so the payer gets a tax-correct receipt. The line is priced tax inclusive, so the amount charged stays the host's invoice total. Needs Stripe Tax set up in the Stripe dashboard.
| `three_d_secure` | select | no | `automatic` (Stripe's own default) or `any`, which asks for authentication on every card that supports it (`payment_method_options[card][request_three_d_secure]`).
| `statement_descriptor_suffix` | text | no | Up to 22 characters added to the card statement text. The characters Stripe refuses are removed, and a value without a letter is not sent.
| `payment_method_types` | select | no | `dashboard` (default) lets Stripe choose from the dashboard settings. The other choices name the types Checkout offers: card, SEPA Direct Debit (needs EUR) and BACS Direct Debit (needs GBP). These apply to one-off payments; saved methods stay cards only.

### Limits

The return address must be an absolute `https` address. The three-decimal currencies (BHD, JOD, KWD, OMR, TND) take amounts that end in 0 in the thousandths place; any other amount is refused instead of rounded. A failure to reach Stripe, a timeout or an answer that is not a session is raised as `StripeApiException`, like an error status.

## Webhooks

The plugin declares one callback route in `plugin.json` (`api.callbacks`, with the `endpoints` capability) and receives it through `IPluginEndpoints`. In the Stripe dashboard add a webhook endpoint with this URL, replacing the host name with your panel's:

```text
https://<your panel>/api/plugins/stripe/callback/webhook
```

(`/api/plugins/{id}/callback/<path>`, with the plugin id `stripe` and the path `/webhook`.) Subscribe it to `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `checkout.session.expired`, `charge.refunded`, `charge.dispute.created`, `charge.dispute.closed`, `refund.failed`, `refund.updated`, `payment_intent.payment_failed`, `setup_intent.succeeded` and `setup_intent.setup_failed`, then paste its `whsec_` signing secret into the `webhook_secret` setting.

What the plugin does with a delivery:

- It verifies `Stripe-Signature` over the exact raw body with the saved secret. A missing, wrong or stale (older than five minutes) signature is answered `400` text/plain and nothing is read from the body. With no `webhook_secret` saved every delivery is answered `400`.
- A verified event is recorded once in the plugin store under its event id, with a time to live of seven days (the store's own maximum is 30), through one atomic write, so old markers expire instead of filling the store's 1000 key quota. A redelivery of the same event is answered `200` and changes nothing. When the host's store cannot expire keys, or its quota is full, the event is still answered `200` and logged but not recorded, with a warning.
- Disputes, failed refunds, failed payments and failed saves of a method are logged as warnings with the event id and the payment intent, since the SDK gives the plugin no way to hand them to the host.
- An event type the plugin does not act on is answered `200`, so Stripe does not keep retrying it.
- The SDK gives a callback no way to settle a payment, so the webhook never decides a payment's state. Payments settle through `GetStatusAsync`, which the host's reconciliation polls and which always reads Stripe's own state.

## Stored credentials

The plugin implements the SDK's `IStoredCredentialPlugin` (the `storedCredentials` capability in `plugin.json`), so the host can keep a client's card at Stripe and charge it for renewals without the payer present. The host keeps the consent, the per invoice claim and the renewal policy; the plugin holds the Stripe part. The secret key needs write access to customers, payment methods, PaymentIntents and Checkout Sessions (a restricted `rk_` key must allow them).

| Step | How it works at Stripe |
|---|---|
| Customer | `EnsureCustomerAsync` searches customers by the host's client reference (kept in the metadata as `clientReference`) and checks the reference of each hit exactly. With none found it creates the customer with an `Idempotency-Key` built from the reference and the contact details, so a repeat within a day answers the same customer. A client reference is 1 to 128 letters, digits and `. _ : -`. |
| Save a card | `BeginSaveMethodAsync` opens a Checkout Session in `setup` mode for the customer (cards only) and returns it in `Redirect` mode with `RedirectUrl`, so the payer types the card on Stripe's page and the card number never passes through the plugin or the host. Stripe creates the SetupIntent behind the session for off session use. The return address must be https. |
| Finish saving | `CompleteSaveMethodAsync` only reads the session and its SetupIntent, so it can be repeated and always answers the same card. An open, expired, unknown or malformed session id answers `Saved = false` and never throws. |
| List, default, remove | `ListMethodsAsync` lists the customer's cards live (brand through a table, last four digits, expiry, default flag). `SetDefaultMethodAsync` sets `invoice_settings.default_payment_method`. `RemoveMethodAsync` detaches the card. A card that is not attached to the customer is never changed or detached. |
| Charge | `ChargeAsync` first looks the host's key up among the customer's intents and answers the intent it finds, because Stripe forgets an `Idempotency-Key` after 24 hours and a late repeat would otherwise charge twice. Only when none carries the key does it create a PaymentIntent with `confirm=true` and `off_session=true` for the saved card. The key is sent as `Idempotency-Key: storedcharge-<key>` and stored in the intent's metadata as `hostChargeKey`. The currency must be the one the plugin instance is set to, and the amount is converted in the same place as for Checkout. |
| Declined | A refusal is a `Declined` outcome, not an exception, only when Stripe documents its code as final: `card_declined` (with no decline code, or one of the documented final decline codes such as `insufficient_funds`, `incorrect_address` or `lost_card`), and the error codes whose Stripe description speaks of a declined, restricted, expired or incorrect payment method or of a failed authentication: `expired_card`, `expired_payment_method`, `incorrect_cvc`, `incorrect_number`, `incorrect_address`, `incorrect_postal_code`, `insufficient_funds`, `authentication_failure`, `payment_method_provider_decline`, `payment_method_restricted`, `payment_method_customer_decline` and the other card codes in `StripeRefusalCodes`. A failure Stripe documents as passing (`processing_error`, `try_again_later`, `issuer_not_available`, `rate_limit`, `lock_timeout`, `api_error`, `payment_method_not_available`, and `card_declined` with a decline code such as `reenter_transaction`) is `Pending`. A code in no table, or none at all, is raised as a `StripeApiException` because it is unknown whether the charge was refused. The tables were checked against Stripe's error code and decline code references. Three error codes are left out on purpose, because their description says an attempt failed or timed out and names no refusal: `payment_method_provider_timeout`, `payment_intent_payment_attempt_failed` and `payment_intent_payment_attempt_expired`. The decline code `mobile_device_authentication_required` (card readers) and the decline codes of local payment methods are left out too, since this plugin charges saved cards online. All of these are raised. |
| Authentication | When the issuer asks for authentication (`authentication_required` or `authentication_not_handled`, as the error code or as the decline code of a declined card) the same intent is confirmed again with the payer present and the host's return address. Stripe then names its authentication page, and the outcome is `ActionRequired` with that page. Without a return address the charge is `Declined`. After the payer authenticates, `FindChargeAsync` reports the settled outcome. An intent whose page the payer never opens stays open in `requires_action` at Stripe until the payer finishes it or it is cancelled in the Dashboard; the plugin does not cancel it, and a repeat with the same key answers that same intent. |
| Recovery | `FindChargeAsync` reads the customer's newest 100 PaymentIntents (a list, which Stripe answers at once, so a charge made a moment ago is found) and finds the intent whose metadata carries the key. When the customer has older intents too, one search on the customer and the key (`/v1/payment_intents/search`) looks for it among them, so the lookup is at most two calls however long the history is. `Found = false` is answered only when the list reached its end, or when the search found no intent with the key and holds no more matches than it returned. If Stripe fails it raises. It also raises (kind `LookupIncomplete`) when the customer has older intents and the key contains a quote or a backslash, which is never put into a search query, or when the search holds more matches than it returned. |

A charge is reported as `Succeeded` only with the intent's own id, a positive amount received and a currency the plugin offers, and only when the intent belongs to the customer and carries the key that was asked about. Anything less is `Pending` with a warning, which the host never treats as paid. A 429 or a 5xx, a timeout and a broken connection are raised (`StripeApiException`), because it is then unknown whether money moved.

### Imported ids

The host may hand the plugin a customer id and a payment method id that came from an import. Both are checked before use: a customer id is `cus_` and a payment method id is `pm_` followed by letters, digits and underscores, so neither can alter a request path. Before a charge, a default change or a detach, the payment method is read and must be a card attached to that customer. A card attached to nobody, to another customer or unknown to Stripe is declined for a charge and refused for a default change; removing it does nothing.

### Limits

- Cards only. A saved method of another type is not charged.
- `ListMethodsAsync` lists up to 100 cards of a customer.
- Stripe's search lags behind writes: under a minute normally, and up to an hour in an outage, as Stripe documents. A customer created a moment ago may not be found by the customer search yet; the create call's `Idempotency-Key` is the protection against a duplicate customer within a day. The search for an old charge is used only for intents older than the customer's newest 100, and the plugin assumes that one customer is not charged 100 times within that time, so an intent the search cannot show yet is among the newest 100 that the list returned.
- Stripe documents that search is not available to businesses in India, so there the customer search of `EnsureCustomerAsync` and the search for an old charge cannot be used.
- A payment that asks to save the method (`PaymentInstruction.SavePaymentMethod`) and carries the Stripe customer the host got from `EnsureCustomerAsync` keeps its card on that customer for off session use. The setup page above saves a card without a payment.

## Not covered

Stripe's card element embedded in host pages (the plugin has no front end part, so the save mode is always a redirect). Waiting for an SDK change: reacting to disputes and refund events in the host, a checkout expiry that follows the invoice due date (the instruction carries no due date), a per session currency, and `TransactionId` on a refund instruction. Not done because they need a live account or an owner decision: SEPA and BACS Direct Debit as saved methods (the saved method model is cards only), and the Billing Portal for client self service of payment methods (the host has no screen to open it from).

## Develop

Needs the .NET 8 SDK and nothing else: no Hostpanel checkout, no running host and no network access to the gateway. The gateway is replaced by a stand-in in the tests.

```bash
dotnet build -c Release
dotnet test -c Release --no-build
```

Layout:

```text
src/Innovayse.Hostpanel.Plugins.Stripe/        the plugin project: Domain, Application, Infrastructure
tests/Innovayse.Hostpanel.Plugins.Stripe.Tests/ tests that mirror the layers, plus the architecture test
plugin.json                                 manifest version 2
assets/icon.svg                             the plugin icon named by "icon" in plugin.json (plain SVG, no script or external reference)
screenshots/stripe-cover.webp               the cover image the marketplace shows (WebP, at most 2 MiB), shipped in the package
design/stripe-cover.svg                     the editable source of the cover image (not packaged)
scripts/package.sh                          stages the folder that is signed and zipped
rules/                                      the house rules, read them before a change
.github/workflows/                          ci.yml and release.yml
```

Dependencies point inward only: Infrastructure uses Application and Domain, Application uses Domain. See [CONTRIBUTING.md](CONTRIBUTING.md) and [rules/README.md](rules/README.md).

## Signing and release

1. Bump `version` in `plugin.json` and `Version` in `src/Innovayse.Hostpanel.Plugins.Stripe/Innovayse.Hostpanel.Plugins.Stripe.csproj` (a test fails when they differ) and add a `CHANGELOG.md` section headed `## [X.Y.Z]` with at least 10 characters of notes: the file ships inside the package, the marketplace shows that section as the release notes, and the release stops without it.
2. Merge, then push a tag `v<version>` that equals the manifest version.
3. `release.yml` builds and tests without any secret, then a second job in the protected `release` environment signs the staged folder (the plugin assembly, `plugin.json`, `assets/icon.svg`, `screenshots/` and `LICENSE` only) and attaches the signed zip and its checksum to a GitHub release. A third job, `publish`, then uploads that signed zip to the plugin marketplace (see Marketplace below).

The signing tool is checked out from the public Hostpanel repository at the commit held in the repository variable `HOSTPANEL_SIGNER_REF`, so the format a package is signed in is the code the host verifies it with. To move it, change that variable in a reviewed change.

One-time repository setup:

* Create an environment named `release`. Restrict it to the `v*` tags and require a reviewer.
* Add two environment secrets: `PLUGIN_SIGNING_KEY`, the base64 of the 32-byte Ed25519 private key as the signer's `keygen` command writes it, and `PLUGIN_SIGNING_KEY_ID`, the key id operators trust (1 to 64 characters of `a-z`, `0-9`, `.`, `-`, `_`).
* Add the repository variable `HOSTPANEL_SIGNER_REF`, the commit of the Hostpanel repository to sign with.
* Add the secret `HOSTPANEL_PLUGINS_API_KEY` to the `release` environment and the variable `HOSTPANEL_PLUGINS_API_URL` (organization or repository level), see Marketplace below.
* Generate the key with the signer on a machine outside any git working tree and keep the private key in a password manager. The private key is never committed.

## Marketplace

After the GitHub release the `publish` job uploads the signed zip, downloaded from that release, to the plugin marketplace (`POST /v1/plugins/stripe/versions`) under the official publisher. The workflow cannot change the listing or its pricing; those are marketplace settings. Required configuration, by name only:

| Name | Kind | Where | Meaning |
|---|---|---|---|
| `HOSTPANEL_PLUGINS_API_KEY` | secret | `release` environment | Upload-only organization API key (it starts with `hpk_`) of the official publisher. |
| `HOSTPANEL_PLUGINS_API_URL` | variable | organization or repository | The https origin of the marketplace API: an `innovayse.com` subdomain (`https://<name>.innovayse.com`), without a path, port or user info. |

The `sign` job refuses to start when either is missing or the URL is not an `innovayse.com` https origin, before anything is signed or released, so publishing is never skipped silently. The key is read from the environment only and is never printed. A re-run is safe: when the GitHub release for the tag already exists, the `plan` job skips building, signing and creating it, and the `publish` job uploads the signed zip downloaded from that release (after checking its sha256), so the marketplace always gets the same bytes. A `409 VERSION_ALREADY_PUBLISHED` counts as success only when the sha256 the marketplace reports for that version equals the release asset's; a different package under the same version fails the job. A `201` whose version status is `InReview` is reported as a warning and in the job summary: the version is stored but is not offered until a marketplace administrator publishes it. Any other answer fails the job with the API's error type and detail, printed inside a stop-commands block so server text cannot start a workflow command.

To retry only the upload for an existing release, run the `Release` workflow by hand (workflow_dispatch) from the tag ref itself and enter the same tag as the `tag` input. It runs the `publish` job alone, in the `release` environment. Before the first release the owner reserves the id `stripe` under the official publisher, accepts the publisher agreement and registers the signing public key there.

## Licence

GNU Affero General Public License v3.0 or later, the same as Hostpanel. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
