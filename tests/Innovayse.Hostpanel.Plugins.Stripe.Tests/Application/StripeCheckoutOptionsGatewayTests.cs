using Hostpanel.Sdk.Plugins.Payment;
using Innovayse.Hostpanel.Plugins.Stripe.Tests.Fixtures;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests.Application;

/// <summary>What the gateway sends to Stripe because of the payer's e-mail address and the Checkout settings.</summary>
public sealed class StripeCheckoutOptionsGatewayTests
{
    /// <summary>The harness that wires a gateway to the stand-in Stripe API.</summary>
    private readonly StripeGatewayHarness _harness = new();

    /// <summary>Builds the payment the tests open.</summary>
    /// <returns>An instruction without an e-mail address.</returns>
    private static PaymentInstruction Instruction()
    {
        return new PaymentInstruction("INV7-1700000000", 1001, "https://portal.example.com/payment/result?invoice=7", "Invoice #7", "en");
    }

    /// <summary>Opens a payment and returns the request it made.</summary>
    /// <param name="instruction">The payment to open.</param>
    /// <param name="settings">The settings that replace the defaults of the harness.</param>
    /// <returns>The recorded request to Stripe.</returns>
    private async Task<RecordedRequest> OpenAsync(PaymentInstruction instruction, Dictionary<string, string?>? settings = null)
    {
        _harness.Stripe.Enqueue(StripeGatewayHarness.OpenSession);
        await _harness.Create(settings).CreatePaymentAsync(instruction, CancellationToken.None);
        return _harness.Stripe.Requests.Last();
    }

    /// <summary>With no settings saved the session carries none of the optional fields, so an installed plugin behaves as before.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithNoSettings_SendsNoOptionalFieldsAsync()
    {
        var request = await OpenAsync(Instruction());

        request.Body.Should().NotContain("automatic_tax")
            .And.NotContain("invoice_creation")
            .And.NotContain("request_three_d_secure")
            .And.NotContain("statement_descriptor_suffix")
            .And.NotContain("payment_method_types")
            .And.NotContain("customer_email")
            .And.NotContain("receipt_email");
    }

    /// <summary>The payment's own text goes to Stripe as the description of the payment intent, so the dashboard can be matched to the invoice.</summary>
    [Fact]
    public async Task CreatePaymentAsync_SendsTheDescriptionOfThePaymentIntentAsync()
    {
        var request = await OpenAsync(Instruction());

        request.Body.Should().Contain("payment_intent_data%5Bdescription%5D=Invoice+%237");
    }

    /// <summary>The payer's address prefills the page and is where Stripe sends the receipt.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithAPayerEmail_PrefillsTheSessionAndSetsTheReceiptAddressAsync()
    {
        var request = await OpenAsync(Instruction() with { PayerEmail = "payer@example.com" });

        request.Body.Should().Contain("customer_email=payer%40example.com")
            .And.Contain("payment_intent_data%5Breceipt_email%5D=payer%40example.com");
    }

    /// <summary>Stripe refuses an e-mail address beside a customer, so with a customer only the receipt address is sent.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithACustomer_DoesNotSendCustomerEmailAsync()
    {
        var request = await OpenAsync(
            Instruction() with { PayerEmail = "payer@example.com", SavePaymentMethod = true, CustomerRef = "cus_Test1" });

        request.Body.Should().Contain("customer=cus_Test1")
            .And.NotContain("customer_email")
            .And.Contain("receipt_email");
    }

    /// <summary>A malformed address is dropped instead of making Stripe refuse the session.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithAMalformedPayerEmail_SendsNoAddressAsync()
    {
        var request = await OpenAsync(Instruction() with { PayerEmail = "not an address" });

        request.Body.Should().NotContain("customer_email").And.NotContain("receipt_email");
    }

    /// <summary>Automatic tax prices the line tax inclusive, so the total stays the invoice total, and asks Stripe for an invoice.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithAutomaticTax_PricesTheLineTaxInclusiveAndCreatesAnInvoiceAsync()
    {
        var request = await OpenAsync(Instruction(), new() { ["integration:stripe:automatic_tax"] = "true" });

        request.Body.Should().Contain("automatic_tax%5Benabled%5D=true")
            .And.Contain("line_items%5B0%5D%5Bprice_data%5D%5Btax_behavior%5D=inclusive")
            .And.Contain("invoice_creation%5Benabled%5D=true")
            .And.Contain("line_items%5B0%5D%5Bprice_data%5D%5Bunit_amount%5D=1001")
            .And.NotContain("customer_update");
    }

    /// <summary>Stripe Tax needs an address on an existing customer, so the payer's entry is copied onto it.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithAutomaticTaxAndACustomer_LetsStripeUpdateTheCustomerAsync()
    {
        var request = await OpenAsync(
            Instruction() with { SavePaymentMethod = true, CustomerRef = "cus_Test1" },
            new() { ["integration:stripe:automatic_tax"] = "true" });

        request.Body.Should().Contain("customer_update%5Baddress%5D=auto").And.Contain("customer_update%5Bname%5D=auto");
    }

    /// <summary>The authentication choice, the descriptor suffix and the payment method types reach the session.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithTheOtherSettings_SendsThemAsync()
    {
        var request = await OpenAsync(
            Instruction(),
            new()
            {
                ["integration:stripe:three_d_secure"] = "any",
                ["integration:stripe:statement_descriptor_suffix"] = "HOSTING",
                ["integration:stripe:payment_method_types"] = "card,sepa_debit",
            });

        request.Body.Should().Contain("payment_method_options%5Bcard%5D%5Brequest_three_d_secure%5D=any")
            .And.Contain("payment_intent_data%5Bstatement_descriptor_suffix%5D=HOSTING")
            .And.Contain("payment_method_types%5B0%5D=card")
            .And.Contain("payment_method_types%5B1%5D=sepa_debit");
    }

    /// <summary>The dashboard choice turns no payment method type on, so Stripe keeps choosing from the dashboard.</summary>
    [Fact]
    public async Task CreatePaymentAsync_WithTheDashboardChoice_SendsNoPaymentMethodTypesAsync()
    {
        var request = await OpenAsync(Instruction(), new() { ["integration:stripe:payment_method_types"] = "dashboard" });

        request.Body.Should().NotContain("payment_method_types");
    }

    /// <summary>A changed setting or address is a new idempotency key, because Stripe refuses a key reused with other parameters.</summary>
    [Fact]
    public async Task CreatePaymentAsync_AChangedSettingOrAddress_UsesAnotherIdempotencyKeyAsync()
    {
        var plain = await OpenAsync(Instruction());
        var withEmail = await OpenAsync(Instruction() with { PayerEmail = "payer@example.com" });
        var withTax = await OpenAsync(Instruction(), new() { ["integration:stripe:automatic_tax"] = "true" });
        var again = await OpenAsync(Instruction());

        new[] { plain.IdempotencyKey, withEmail.IdempotencyKey, withTax.IdempotencyKey }.Should().OnlyHaveUniqueItems();
        again.IdempotencyKey.Should().Be(plain.IdempotencyKey);
    }
}
