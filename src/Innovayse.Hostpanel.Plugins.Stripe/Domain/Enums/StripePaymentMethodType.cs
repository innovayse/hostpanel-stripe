namespace Innovayse.Hostpanel.Plugins.Stripe.Domain.Enums;

/// <summary>The kinds of Stripe payment method the plugin tells apart.</summary>
internal enum StripePaymentMethodType
{
    /// <summary>A payment card.</summary>
    Card = 1,

    /// <summary>A SEPA Direct Debit mandate on a bank account.</summary>
    SepaDebit = 2,

    /// <summary>
    /// A BACS Direct Debit mandate on a bank account; offered on a Checkout page, never saved or charged.
    /// </summary>
    BacsDebit = 3,

    /// <summary>Any other method Stripe reports; the plugin neither saves nor charges it.</summary>
    Other = 4,
}
