using System.Buffers.Text;
using TercerTiempo.Application.Auth.PasswordReset;

namespace TercerTiempo.Infrastructure.Identity;

// Lo que va detrás de # en el enlace del correo: la cuenta (16 bytes) y el token de Identity (los bytes que firma y cifra
// Data Protection), juntos en base64url para que no haya +, / ni = que estropeen la dirección. El token solo vale para
// esa cuenta, así que llevar la cuenta delante no da nada a quien no tenga el enlace entero.
internal static class PasswordResetTokens
{
    private const int UserIdBytes = 16;

    public static string Encode(Guid userId, string identityToken)
    {
        var token = Convert.FromBase64String(identityToken);
        var bytes = new byte[UserIdBytes + token.Length];
        userId.TryWriteBytes(bytes.AsSpan(0, UserIdBytes));
        token.CopyTo(bytes, UserIdBytes);
        return Base64Url.EncodeToString(bytes);
    }

    // Vacío, demasiado largo o que no es de los nuestros: un enlace que no vale, sin más explicaciones.
    public static bool TryDecode(string? value, out Guid userId, out string identityToken)
    {
        userId = Guid.Empty;
        identityToken = "";

        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > PasswordResetToken.MaxLength || !Base64Url.IsValid(text)) return false;

        var bytes = Base64Url.DecodeFromChars(text);
        if (bytes.Length <= UserIdBytes) return false;

        userId = new Guid(bytes.AsSpan(0, UserIdBytes));
        identityToken = Convert.ToBase64String(bytes, UserIdBytes, bytes.Length - UserIdBytes);
        return userId != Guid.Empty;
    }
}
