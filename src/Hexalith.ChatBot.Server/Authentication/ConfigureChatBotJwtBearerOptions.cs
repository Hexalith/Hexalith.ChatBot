using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Authentication;

/// <summary>
/// Applies the shared EventStore JWT bearer validation contract to the ChatBot bearer scheme,
/// or explicitly disables the optional receiver when neither Authority nor SigningKey is configured.
/// </summary>
internal sealed class ConfigureChatBotJwtBearerOptions(
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<ConfigureChatBotJwtBearerOptions> logger) : IConfigureNamedOptions<JwtBearerOptions>
{
    private const string SectionName = "Authentication:JwtBearer";

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.Equals(name, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal))
        {
            return;
        }

        if (!ChatBotJwtAuthentication.IsConfigured(configuration))
        {
            JwtBearerAuthenticationContract.DisableOptionalReceiver(options);
            return;
        }

        JwtBearerAuthenticationOptions contract = configuration
            .GetSection(SectionName)
            .Get<JwtBearerAuthenticationOptions>() ?? new();
        ValidateOptionsResult validation = JwtBearerAuthenticationContract.Validate(
            contract,
            environment,
            SectionName,
            logger);
        if (validation.Failed)
        {
            throw new OptionsValidationException(
                JwtBearerDefaults.AuthenticationScheme,
                typeof(JwtBearerAuthenticationOptions),
                validation.Failures);
        }

        JwtBearerAuthenticationContract.Configure(options, contract);
    }

    public void Configure(JwtBearerOptions options)
        => Configure(JwtBearerDefaults.AuthenticationScheme, options);
}
