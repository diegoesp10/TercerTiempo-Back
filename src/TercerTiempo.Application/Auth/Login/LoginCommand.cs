using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;

namespace TercerTiempo.Application.Auth.Login;

public sealed record LoginCommand(
    [property: Description("Email con el que te diste de alta.")]
    string Email,
    [property: Description("Contraseña.")]
    string Password,
    [property: Description("Mantener la sesión iniciada en este navegador (Jwt:RefreshDays sin usarla); false: se cierra al cerrar el navegador o tras Jwt:SessionHours sin usarla.")]
    bool RememberMe = true) : ICommand<AuthResponse>;

internal sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

internal sealed class LoginHandler(
    IIdentityService identity,
    AccountStores stores,
    ITokenService tokens,
    IAuthSessions sessions) : ICommandHandler<LoginCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var email = command.Email.Trim();

        var userId = await identity.ValidateCredentialsAsync(email, command.Password, cancellationToken)
            ?? throw new InvalidCredentialsException();

        var (type, profileId) = await AccountResolver.IdentifyAsync(userId, stores.Players, stores.Coaches, stores.Clubs, cancellationToken);
        var stamp = await identity.GetSessionStampAsync(userId, cancellationToken);
        var session = await sessions.OpenAsync(userId, command.RememberMe, cancellationToken);
        var token = tokens.CreateToken(userId, email, type, profileId, stamp, session.SessionId);
        var account = await AccountResolver.ForUserAsync(userId, stores, cancellationToken);

        return new AuthResponse(token.AccessToken, token.ExpiresAt, account, session.Refresh);
    }
}
