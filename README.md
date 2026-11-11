# Hostpanel Stripe plugin

[Hostpanel](https://github.com/innovayse/hostpanel) |
[Documentation](https://hostpanel.innovayse.com/docs/) |
[Payment gateway guide](https://hostpanel.innovayse.com/docs/payments/gateways) |
[Stripe on the plugin marketplace](https://plugins-hostpanel.innovayse.com/plugins/stripe) |
[Discord](https://discord.gg/NfqTkyTgD)

**Where to get it.** This plugin has its own page on the [plugin marketplace](https://plugins-hostpanel.innovayse.com/plugins/stripe). **Configuration.** The settings are listed below. For how payment gateways are set up and how online payments are confirmed, see the [payment gateway guide](https://hostpanel.innovayse.com/docs/payments/gateways) in the Hostpanel documentation.

Published by Innovayse. Card payments through [Stripe Checkout](https://docs.stripe.com/payments/checkout) for [Hostpanel](https://github.com/innovayse/hostpanel), as an installable payment plugin. It is built only against the published [`Hostpanel.Sdk`](https://www.nuget.org/packages/Hostpanel.Sdk) package (pinned to 3.1.0) and does not reference the host.

## What it does

| Capability | How |
|---|---|
| Payment | `CreatePaymentAsync` opens a Checkout Session and returns Stripe's hosted page as the redirect. The session id is the gateway order id. |
| Status | `GetStatusAsync` reads the session. `paid` is paid, an `expired` session is declined, a session Stripe does not know is declined, anything else stays pending. The reported amount and currency let the host refuse a mismatch. A paid session without a positive amount, a currency the plugin offers or the id the host asked for stays pending with a warning. |
| Refund | `RefundAsync(RefundInstruction)` finds the payment intent of the paid session and refunds it, fully or in part, passing the host's `RefundId` to Stripe as the `Idempotency-Key` (`refund-<RefundId>`), so a retried refund answers the first one instead of refunding twice. The amount is converted with the currency Stripe charged in. |
| Cancel | `CancelPaymentAsync` expires an open Checkout Session so the payer can no longer pay through it. An already expired session answers `AlreadyCancelled`; a completed or paid one, or one Stripe does not know, answers `NotCancellable` (a refund is the way back). |
| Webhooks | The plugin receives Stripe's webhook through the host's callback route, verifies the `Stripe-Signature` header (HMAC-SHA256, constant-time compare, five minute tolerance) over the raw body, drops a redelivery and answers `200` or `400` as plain text. See Webhooks below. |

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
| `publishable_key` | text | no | The `pk_` key. Checkout does not use it. |
| `webhook_secret` | secret | no | The `whsec_` signing secret of the webhook endpoint. |
| `currency` | select | no | ISO 4217 alpha code invoices are charged in. Defaults to USD. One currency per plugin instance. |

### Limits

The return address must be an absolute `https` address. The three-decimal currencies (BHD, JOD, KWD, OMR, TND) take amounts that end in 0 in the thousandths place; any other amount is refused instead of rounded. A failure to reach Stripe, a timeout or an answer that is not a session is raised as `StripeApiException`, like an error status.

## Webhooks

The plugin declares one callback route in `plugin.json` (`api.callbacks`, with the `endpoints` capability) and receives it through `IPluginEndpoints`. In the Stripe dashboard add a webhook endpoint with this URL, replacing the host name with your panel's:

```text
https://<your panel>/api/plugins/stripe/callback/webhook
```

(`/api/plugins/{id}/callback/<path>`, with the plugin id `stripe` and the path `/webhook`.) Subscribe it to `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `checkout.session.expired` and `charge.refunded`, then paste its `whsec_` signing secret into the `webhook_secret` setting.

What the plugin does with a delivery:

- It verifies `Stripe-Signature` over the exact raw body with the saved secret. A missing, wrong or stale (older than five minutes) signature is answered `400` text/plain and nothing is read from the body. With no `webhook_secret` saved every delivery is answered `400`.
- A verified event is recorded once in the plugin store under its event id. A redelivery of the same event is answered `200` and changes nothing.
- An event type the plugin does not act on is answered `200`, so Stripe does not keep retrying it.
- The SDK gives a callback no way to settle a payment, so the webhook never decides a payment's state. Payments settle through `GetStatusAsync`, which the host's reconciliation polls and which always reads Stripe's own state.

## Not covered

Stripe's card element embedded in host pages, saved payment methods and off session charges. Those need the host's front end and the stored credential contract and are not part of this plugin.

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
