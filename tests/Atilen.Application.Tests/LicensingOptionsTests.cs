using Atilen.Application.Licensing;

namespace Atilen.Application.Tests;

// La API no arranca con una pasarela de licencias que no vale: así un proveedor mal escrito no se queda en la simulada sin
// avisar, y en publicación nadie puede contratar una licencia sin pagar.
public class LicensingOptionsTests
{
    private static LicensingOptions Stripe(string key = "sk_live_123", string webhook = "whsec_123") => new()
    {
        Provider = LicensingOptions.StripeProvider,
        Stripe = new StripeOptions
        {
            SecretKey = key,
            WebhookSecret = webhook,
            SuccessUrl = "https://atilen.example/pago/{CHECKOUT_SESSION_ID}",
            CancelUrl = "https://atilen.example/licencias",
        },
    };

    [Fact]
    public void The_simulated_gateway_is_fine_everywhere_but_in_production()
    {
        Assert.Null(new LicensingOptions().Problem(production: false));
        Assert.Contains("stripe", new LicensingOptions().Problem(production: true));
    }

    [Theory]
    [InlineData("Stripe")]
    [InlineData("")]
    [InlineData("paypal")]
    public void A_misspelled_provider_never_falls_back_to_the_simulated_gateway(string provider) =>
        Assert.Contains("Licensing:Provider", new LicensingOptions { Provider = provider }.Problem(production: false));

    [Fact]
    public void Stripe_needs_its_secret_key_and_the_webhook_secret()
    {
        Assert.Null(Stripe().Problem(production: true));
        Assert.Null(Stripe("rk_live_123").Problem(production: true));
        Assert.Contains("SecretKey", Stripe(key: "").Problem(production: false));
        Assert.Contains("SecretKey", Stripe(key: "pk_live_123").Problem(production: false));
        Assert.Contains("WebhookSecret", Stripe(webhook: "").Problem(production: false));
        Assert.Contains("WebhookSecret", Stripe(webhook: "secreto").Problem(production: false));
    }

    [Fact]
    public void Production_charges_with_the_live_keys_only()
    {
        Assert.Null(Stripe("sk_test_123").Problem(production: false));
        Assert.Contains("sk_live_", Stripe("sk_test_123").Problem(production: true));
        Assert.Contains("sk_live_", Stripe("rk_test_123").Problem(production: true));
    }

    [Fact]
    public void The_return_page_after_paying_carries_the_session()
    {
        var options = Stripe();
        options.Stripe.SuccessUrl = "https://atilen.example/pago";
        Assert.Contains("SuccessUrl", options.Problem(production: true));

        options = Stripe();
        options.Stripe.CancelUrl = "licencias";
        Assert.Contains("CancelUrl", options.Problem(production: true));
    }
}
