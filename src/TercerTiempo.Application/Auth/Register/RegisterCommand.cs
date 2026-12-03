using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Auth.Verification;
using FluentValidation.Results;
using TercerTiempo.Application.Clubs;
using TercerTiempo.Application.Clubs.Catalog;
using TercerTiempo.Application.Clubs.Invitations;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Coaches;
using TercerTiempo.Application.Coaches.Appointments;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Players;
using TercerTiempo.Application.Players.Invites;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Auth.Register;

public sealed record RegisterCommand(
    [property: Description("Email de acceso. Debe ser único.")]
    string Email,
    [property: Description("Al menos 10 caracteres con mayúscula, minúscula, número y símbolo.")]
    string Password,
    [property: Description("La misma contraseña otra vez: tienen que coincidir.")]
    string ConfirmPassword,
    [property: Description("Cuerpo técnico: nombre y apellidos. Club: nombre tal y como figura en GET /api/clubs/catalog. Jugadores: se ignora, el nombre es el de la ficha del código; sin club (independent), nombre y apellidos.")]
    string? DisplayName,
    [property: Description("Player (jugador), Coach (cuerpo técnico) o Club.")]
    AccountType AccountType,
    [property: Description("Solo jugadores: Goalkeeper, Defender, Midfielder o Forward. Con código, opcional (si falta se toma la de la ficha); sin club (independent), obligatoria.")]
    Position? Position,
    [property: Description("Opcional, formato yyyy-MM-dd. Jugadores: mínimo 14 años.")]
    DateOnly? BirthDate,
    [property: Description("Cuerpo técnico: código de acceso que te ha entregado tu club. Jugadores: código personal de tu ficha, generado por tu club o entrenador; al crear la cuenta quedas vinculado a ella. Club: código de invitación a la beta (obligatorio si GET /api/auth/registration-options lo indica).")]
    string? AccessCode,
    [property: Description("Solo jugadores y cuerpo técnico: true para darse de alta sin club. No lleva código; empieza con un mes de prueba de la licencia individual y después necesita la licencia. Puede entrar en un club más adelante con el código que le den (POST /api/players/me/squad o /api/coaches/me/appointments/redeem).")]
    bool Independent = false) : ICommand<AuthResponse>;

internal sealed class RegisterValidator : AbstractValidator<RegisterCommand>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty()
            .MinimumLength(PasswordPolicy.MinLength).WithCatalogMessage(ErrorCode.AuthPasswordTooShort, PasswordPolicy.MinLength)
            .MaximumLength(PasswordPolicy.MaxLength).WithCatalogMessage(ErrorCode.AuthPasswordTooLong, PasswordPolicy.MaxLength);
        RuleFor(x => x.ConfirmPassword).Equal(x => x.Password).WithCatalogMessage(ErrorCode.AuthPasswordMismatch);
        RuleFor(x => x.Independent).Equal(false).When(x => x.AccountType == AccountType.Club)
            .WithCatalogMessage(ErrorCode.AuthIndependentNotForClubs);
        RuleFor(x => x.DisplayName).NotEmpty().When(x => x.AccountType != AccountType.Player || x.Independent);
        RuleFor(x => x.DisplayName).MaximumLength(120);
        RuleFor(x => x.DisplayName).MaximumLength(100).When(x => x.AccountType == AccountType.Player);
        RuleFor(x => x.AccountType).IsInEnum();
        RuleFor(x => x.Position).IsInEnum().When(x => x.Position.HasValue);
        RuleFor(x => x.Position).NotNull().When(x => x.AccountType == AccountType.Player && x.Independent)
            .WithCatalogMessage(ErrorCode.AuthPositionRequired);
        RuleFor(x => x.AccessCode).NotEmpty().When(x => x.AccountType == AccountType.Coach && !x.Independent)
            .WithCatalogMessage(ErrorCode.AuthAccessCodeRequired);
        RuleFor(x => x.AccessCode).NotEmpty().When(x => x.AccountType == AccountType.Player && !x.Independent)
            .WithCatalogMessage(ErrorCode.AuthInviteCodeRequired);
        RuleFor(x => x.AccessCode).MaximumLength(20);
    }
}

internal sealed class RegisterHandler(
    IIdentityService identity,
    AccountStores stores,
    AppointmentRedemption redemption,
    IClubInvitationStore clubInvitations,
    IOptions<RegistrationOptions> registration,
    IUnitOfWork unitOfWork,
    ITokenService tokens,
    IAuthSessions sessions,
    AccountVerificationSender verification) : ICommandHandler<RegisterCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(RegisterCommand command, CancellationToken cancellationToken)
    {
        var email = command.Email.Trim();
        var now = stores.Clock.GetUtcNow();

        // El código y el club se comprueban antes de crear el usuario para no dejar cuentas huérfanas si no valen.
        // Sin club (independent) no hay código que comprobar: si llega alguno, se ignora.
        CoachAppointment? appointment = null;
        if (command.AccountType == AccountType.Coach && !command.Independent)
            appointment = await redemption.FindRedeemableAsync(command.AccessCode!, cancellationToken);

        InviteMatch? invite = null;
        if (command.AccountType == AccountType.Player && !command.Independent)
        {
            invite = await InviteLookup.FindAsync(command.AccessCode!, stores.Squads, cancellationToken);
            await stores.Licenses.EnsureTeamLicensedAsync(invite.Squad.TeamId, cancellationToken);
        }

        ClubCatalogEntry? clubEntry = null;
        ClubInvitation? clubInvitation = null;
        if (command.AccountType == AccountType.Club)
        {
            if (registration.Value.ClubInviteRequired)
                clubInvitation = await FindClubInvitationAsync(command.AccessCode, now, cancellationToken);
            clubEntry = clubInvitation?.TeamId is { } invitedTeam
                ? await InvitedClubAsync(invitedTeam, command.DisplayName, cancellationToken)
                : await FindClubAsync(command.DisplayName!, cancellationToken);
        }

        var userId = await identity.CreateUserAsync(email, command.Password, cancellationToken);

        Guid profileId;

        // La cuenta nace sin confirmar y se confirma en el mismo guardado que su perfil. Si algo falla antes, se borra:
        // nunca queda una cuenta a medias ocupando el email.
        try
        {
            switch (command.AccountType)
            {
                // Sin club: su nombre, su posición y la prueba de su licencia individual, que empieza hoy.
                case AccountType.Player when command.Independent:
                    var ownPlayer = Player.Register(userId, command.DisplayName!.Trim(), command.Position!.Value, command.BirthDate, now);
                    stores.Players.Add(ownPlayer);
                    await stores.Licenses.StartIndividualTrialAsync(LicenseHolder.Player, ownPlayer.Id, cancellationToken);
                    profileId = ownPlayer.Id;
                    break;

                case AccountType.Coach when command.Independent:
                    var ownCoach = Coach.Register(userId, command.DisplayName!.Trim(), now);
                    stores.Coaches.Add(ownCoach);
                    await stores.Licenses.StartIndividualTrialAsync(LicenseHolder.Coach, ownCoach.Id, cancellationToken);
                    profileId = ownCoach.Id;
                    break;

                case AccountType.Player:
                    var (squad, entry) = invite!;
                    var player = Player.Register(userId, entry.FullName, command.Position ?? entry.Position ?? Position.Midfielder, command.BirthDate, now);
                    stores.Players.Add(player);
                    squad.LinkPlayer(entry.Id, player.Id);
                    profileId = player.Id;
                    break;

                case AccountType.Coach:
                    var coach = Coach.Register(userId, command.DisplayName!, now);
                    stores.Coaches.Add(coach);
                    await redemption.RedeemAsync(appointment!, coach, now, cancellationToken);
                    profileId = coach.Id;
                    break;

                default:
                    var club = Club.Register(userId, clubEntry!.Name, now);
                    foreach (var team in clubEntry.Teams)
                    {
                        if (await stores.Clubs.GetByTeamAsync(team.Team.Id, cancellationToken) is null)
                            club.AddTeam(team.Team.Id, now);
                    }
                    stores.Clubs.Add(club);
                    clubInvitation?.Redeem(club.Id, now);
                    profileId = club.Id;
                    break;
            }

            await identity.ConfirmUserAsync(userId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await identity.DiscardUnconfirmedUserAsync(userId);
            throw;
        }

        // Darse de alta no verifica la cuenta: le llega al correo el enlace para hacerlo. Sin envío configurado no sale, y
        // lo puede pedir después desde su cuenta.
        await verification.SendAsync(userId, cancellationToken);

        var stamp = await identity.GetSessionStampAsync(userId, cancellationToken);
        var session = await sessions.OpenAsync(userId, true, cancellationToken);
        var token = tokens.CreateToken(userId, email, command.AccountType, profileId, stamp, session.SessionId);
        var account = await AccountResolver.ForUserAsync(userId, stores, cancellationToken);
        return new AuthResponse(token.AccessToken, token.ExpiresAt, account, session.Refresh);
    }

    private async Task<ClubInvitation> FindClubInvitationAsync(string? code, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw InvalidAccessCode(ErrorCode.AuthClubInviteRequired);

        var invitation = await clubInvitations.GetByCodeAsync(InviteCodes.Normalize(code), cancellationToken);
        return invitation is not null && invitation.IsUsable(now) ? invitation : throw InvalidAccessCode(ErrorCode.AuthClubInviteInvalid);
    }

    private static ValidationException InvalidAccessCode(string code) =>
        new([new ValidationFailure(nameof(RegisterCommand.AccessCode), ErrorCatalog.Template(code)) { ErrorCode = code }]);

    private async Task<ClubCatalogEntry> FindClubAsync(string name, CancellationToken cancellationToken)
    {
        var normalized = NameNormalizer.Normalize(name);
        var catalog = await ClubCatalog.LoadAsync(stores, cancellationToken);
        var entry = catalog.FirstOrDefault(e => e.NormalizedName == normalized) ?? throw ClubNameError(ErrorCode.AuthClubNotInCatalog);
        return await EnsureNotRegisteredAsync(entry, cancellationToken);
    }

    // La invitación es para un club concreto: se da de alta ese y no otro, aunque llegue otro nombre.
    private async Task<ClubCatalogEntry> InvitedClubAsync(Guid teamId, string? name, CancellationToken cancellationToken)
    {
        var entry = ClubCatalog.ForTeam(await ClubCatalog.LoadAsync(stores, cancellationToken), teamId)
            ?? throw ClubNameError(ErrorCode.AuthClubNotInCatalog);
        if (!string.IsNullOrWhiteSpace(name) && NameNormalizer.Normalize(name) != entry.NormalizedName)
            throw ClubNameError(ErrorCode.AuthClubInviteOtherClub, entry.Name);
        return await EnsureNotRegisteredAsync(entry, cancellationToken);
    }

    private async Task<ClubCatalogEntry> EnsureNotRegisteredAsync(ClubCatalogEntry entry, CancellationToken cancellationToken) =>
        await stores.Clubs.GetByNormalizedNameAsync(entry.NormalizedName, cancellationToken) is null
            ? entry
            : throw new ConflictException(ErrorCode.AuthClubAlreadyRegistered, entry.Name);

    private static ValidationException ClubNameError(string code, params object[] args) =>
        new([new ValidationFailure(nameof(RegisterCommand.DisplayName), ErrorCatalog.Format(code, args)) { ErrorCode = code, CustomState = args }]);
}
