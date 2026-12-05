using Microsoft.Extensions.Logging.Abstractions;
using Atilen.Application.Abstractions.Email;
using Atilen.Application.Auth;
using Atilen.Application.Auth.Verification;

namespace Atilen.Application.Tests;

// Para las pruebas del alta que no miran el correo de verificación: sin envío configurado, el alta no lo manda ni busca
// nada más (lo prueba AccountVerificationTests).
internal static class NoVerificationEmail
{
    public static AccountVerificationSender Sender(AccountStores stores) => new(
        null!, stores.Players, stores.Coaches, stores.Clubs, new OffOutbox(), new VerificationLinkLimiter(TimeProvider.System),
        NullLogger<AccountVerificationSender>.Instance);

    private sealed class OffOutbox : IEmailOutbox
    {
        public bool Available => false;
        public bool Enqueue(EmailMessage message) => false;
        public string WebLink(string pathAndFragment) => pathAndFragment;
    }
}
