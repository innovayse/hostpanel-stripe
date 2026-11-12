using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Manifest;
using Hostpanel.Sdk.Plugins.Payment;
using Hostpanel.Sdk.Plugins.StoredCredentials;
using Innovayse.Hostpanel.Plugins.Stripe.Application;
using Innovayse.Hostpanel.Plugins.Stripe.Domain;
using Innovayse.Hostpanel.Plugins.Stripe.Infrastructure.Configuration;

namespace Innovayse.Hostpanel.Plugins.Stripe.Tests;

/// <summary>
/// The shipped <c>plugin.json</c>, read the way the host reads it: it must parse, agree with the assembly it sits
/// beside, and declare settings the plugin really reads.
/// </summary>
public sealed class PluginManifestTests
{
    /// <summary>The options the host deserialises manifests with.</summary>
    private static readonly JsonSerializerOptions HostOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Reads the manifest copied beside the test assembly.</summary>
    /// <returns>The manifest.</returns>
    private static PluginManifest Read()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "plugin.json");
        return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), HostOptions)
            ?? throw new InvalidOperationException("plugin.json is empty.");
    }

    /// <summary>The manifest is version 2, a payment plugin, with the contract level the host accepts.</summary>
    [Fact]
    public void Manifest_DeclaresAVersionTwoPaymentPlugin()
    {
        var manifest = Read();

        manifest.ManifestVersion.Should().Be(2);
        manifest.Id.Should().Be(StripePaymentGateway.PluginId);
        manifest.Type.Should().Be(PluginType.Payment);
        manifest.SdkVersion.Should().Be("1.0");
        manifest.Capabilities.Should().Equal(PluginCapabilities.Endpoints, PluginCapabilities.StoredCredentials);
        manifest.Api.Client.Should().BeEmpty();
        manifest.Api.Admin.Should().BeEmpty();
    }

    /// <summary>
    /// The capability storedCredentials is listed exactly because the entry point implements the stored credential
    /// interface, and the pages the payer is sent to are among the external origins the manifest declares.
    /// </summary>
    [Fact]
    public void Manifest_DeclaresTheStoredCredentialCapabilityTheCodeImplements()
    {
        var manifest = Read();

        typeof(IStoredCredentialPlugin).IsAssignableFrom(typeof(StripePaymentGateway)).Should().BeTrue();
        manifest.Capabilities.Should().Contain(PluginCapabilities.StoredCredentials);
        manifest.ExternalOrigins.Should().BeEquivalentTo("https://checkout.stripe.com", "https://hooks.stripe.com");
    }

    /// <summary>The webhook is declared as a callback route, with no permission and no streaming, and the entry point answers it as an endpoint plugin.</summary>
    [Fact]
    public void Manifest_DeclaresTheWebhookAsACallbackRoute()
    {
        var manifest = Read();

        var route = manifest.Api.Callbacks.Should().ContainSingle().Subject;
        route.Method.Should().Be(PluginRouteMethod.Post);
        route.Path.Should().Be(StripeWebhookEndpoint.Route);
        manifest.Api.CallbackProblems().Should().BeEmpty();
        typeof(IPluginEndpoints).IsAssignableFrom(typeof(StripePaymentGateway)).Should().BeTrue("the capability endpoints promises the interface");
        typeof(IPaymentCancelPlugin).IsAssignableFrom(typeof(StripePaymentGateway)).Should().BeTrue();
    }

    /// <summary>The manifest version is the version of the assembly, so a release cannot ship them out of step.</summary>
    [Fact]
    public void Manifest_VersionMatchesTheAssembly()
    {
        var assemblyVersion = typeof(StripePaymentGateway).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

        Read().Version.Should().Be(assemblyVersion);
    }

    /// <summary>The entry point names a type that exists and implements the payment contract.</summary>
    [Fact]
    public void Manifest_EntryPointIsThePaymentGateway()
    {
        var type = typeof(StripePaymentGateway).Assembly.GetType(Read().EntryPoint);

        type.Should().Be(typeof(StripePaymentGateway));
        typeof(IPaymentPlugin).IsAssignableFrom(type).Should().BeTrue();
    }

    /// <summary>The credentials are typed secrets, so the host stores them encrypted and never returns them.</summary>
    [Fact]
    public void Manifest_DeclaresTheSecretKeyAndWebhookSecretAsSecrets()
    {
        var settings = Read().GetSettings().ToDictionary(setting => setting.Key);

        settings[StripeConfigKeys.SecretKey].Type.Should().Be(PluginSettingType.Secret);
        settings[StripeConfigKeys.SecretKey].Required.Should().BeTrue();
        settings[StripeConfigKeys.WebhookSecret].Type.Should().Be(PluginSettingType.Secret);
        settings[StripeConfigKeys.PublishableKey].Type.Should().Be(PluginSettingType.Text);
        settings[StripeConfigKeys.Currency].Type.Should().Be(PluginSettingType.Select);
    }

    /// <summary>The settings declared are exactly the keys the code reads, and no secret has a default or a visible placeholder value.</summary>
    [Fact]
    public void Manifest_DeclaresExactlyTheKeysTheCodeReads()
    {
        var declared = Read().GetSettings().Select(setting => setting.Key);

        declared.Should().BeEquivalentTo(
            new[] { StripeConfigKeys.SecretKey, StripeConfigKeys.PublishableKey, StripeConfigKeys.WebhookSecret, StripeConfigKeys.Currency });
        Read().GetSettings().Where(setting => setting.Type == PluginSettingType.Secret)
            .Should().OnlyContain(setting => setting.Default == null);
    }

    /// <summary>The currency choices are exactly the table the code converts with, and the default is among them.</summary>
    [Fact]
    public void Manifest_CurrencyOptionsMatchTheTable()
    {
        var currency = Read().GetSettings().Single(setting => setting.Key == StripeConfigKeys.Currency);

        currency.Options.Select(option => option.Value).Should().Equal(StripeCurrency.AllAlpha);
        currency.Default.Should().Be(StripeCurrency.DefaultAlpha);
    }

    /// <summary>Every text key the manifest uses is defined in English, and Russian and Armenian define the same keys.</summary>
    [Fact]
    public void Manifest_DefinesEveryTextKeyInAllThreeLanguages()
    {
        var manifest = Read();
        var used = manifest.GetSettings()
            .SelectMany(setting => new[] { setting.Label, setting.Description })
            .Where(text => text is not null && text.StartsWith("setting.", StringComparison.Ordinal))
            .Select(text => text!)
            .ToList();

        used.Should().NotBeEmpty();
        manifest.Locales.Keys.Should().BeEquivalentTo("en", "ru", "hy");
        foreach (var (locale, texts) in manifest.Locales)
        {
            texts.Keys.Should().Contain(used, $"the {locale} texts must define every key the settings use");
            texts.Values.Should().OnlyContain(text => !string.IsNullOrWhiteSpace(text));
        }

        manifest.Locales["ru"].Keys.Should().BeEquivalentTo(manifest.Locales["en"].Keys);
        manifest.Locales["hy"].Keys.Should().BeEquivalentTo(manifest.Locales["en"].Keys);
    }

    /// <summary>The plugin compiles against the SDK major the host requires.</summary>
    [Fact]
    public void Plugin_IsBuiltAgainstSdkThree()
    {
        var sdk = typeof(StripePaymentGateway).Assembly.GetReferencedAssemblies()
            .Single(name => name.Name == "Hostpanel.Sdk");

        sdk.Version!.Major.Should().Be(3);
    }

    /// <summary>
    /// The manifest names an icon inside the package, a hex colour for the fallback block, and the icon file ships
    /// and is a plain SVG: an <c>svg</c> root, no script, no event handler and no reference outside the document.
    /// </summary>
    [Fact]
    public void Manifest_IconIsAPlainSvgInsideThePackage()
    {
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plugin.json")));
        var icon = manifest.RootElement.GetProperty("icon").GetString();

        icon.Should().Be("assets/icon.svg");
        manifest.RootElement.GetProperty("color").GetString().Should().MatchRegex("^#[0-9a-fA-F]{6}$");

        var path = Path.Combine(AppContext.BaseDirectory, icon!);
        File.Exists(path).Should().BeTrue("The icon named by plugin.json must ship beside the manifest.");

        // XDocument.Load refuses a DTD by default, so an entity cannot pull in anything external.
        var root = System.Xml.Linq.XDocument.Load(path).Root!;
        root.Name.LocalName.Should().Be("svg");
        root.Name.NamespaceName.Should().Be("http://www.w3.org/2000/svg");

        var forbidden = new[] { "script", "foreignObject", "iframe", "object", "embed", "image", "a", "animate", "set" };
        foreach (var element in root.DescendantsAndSelf())
        {
            forbidden.Should().NotContain(element.Name.LocalName);

            foreach (var attribute in element.Attributes())
            {
                attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase).Should().BeFalse($"Event handler {attribute.Name.LocalName} is not allowed.");

                if (attribute.Name.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase))
                {
                    attribute.Value.Should().StartWith("#");
                }

                if (attribute.Name.LocalName != "xmlns" && attribute.Name.NamespaceName != "http://www.w3.org/2000/xmlns/")
                {
                    attribute.Value.ToLowerInvariant().Should().NotContain("javascript:");
                    attribute.Value.ToLowerInvariant().Should().NotContain("http:");
                    attribute.Value.ToLowerInvariant().Should().NotContain("https:");
                    attribute.Value.ToLowerInvariant().Should().NotContain("data:");
                }
            }
        }
    }
}
