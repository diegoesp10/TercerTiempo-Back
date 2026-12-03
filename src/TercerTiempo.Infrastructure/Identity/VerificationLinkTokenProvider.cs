using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Auth.Verification;

namespace TercerTiempo.Infrastructure.Identity;

// El token del enlace para verificar la cuenta: firmado y cifrado con Data Protection como el de la contraseña nueva, pero
// con su propia duración (los dos comparten las opciones por defecto, que dejan el de la contraseña en una hora). Lleva la
// SecurityStamp: si cambia la contraseña, el enlace deja de valer y se pide otro.
internal sealed class VerificationLinkTokenProvider(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<VerificationLinkTokenOptions> options,
    ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
    : DataProtectorTokenProvider<ApplicationUser>(dataProtectionProvider, options, logger)
{
    public const string ProviderName = "VerificationLink";
}

internal sealed class VerificationLinkTokenOptions : DataProtectionTokenProviderOptions
{
    public VerificationLinkTokenOptions()
    {
        Name = VerificationLinkTokenProvider.ProviderName;
        TokenLifespan = AccountVerificationPolicy.LinkLifetime;
    }
}
