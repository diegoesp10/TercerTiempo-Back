using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.ChangePassword;
using TercerTiempo.Application.Auth.GetMyAccount;
using TercerTiempo.Application.Auth.Invite;
using TercerTiempo.Application.Auth.Login;
using TercerTiempo.Application.Auth.PasswordReset;
using TercerTiempo.Application.Auth.Register;
using TercerTiempo.Application.Auth.Sessions;
using TercerTiempo.Application.Auth.Verification;
using TercerTiempo.Application.Clubs.Invitations;
using TercerTiempo.Application.Squads;

namespace TercerTiempo.Repository.Auth;

internal sealed class AuthRepository(
    IQueryHandler<GetInviteQuery, SquadInviteDto> getInvite,
    ICommandHandler<RegisterCommand, AuthResponse> register,
    ICommandHandler<LoginCommand, AuthResponse> login,
    IQueryHandler<GetMyAccountQuery, AccountDto?> getMyAccount,
    IQueryHandler<GetRegistrationOptionsQuery, RegistrationOptionsDto> registrationOptions,
    IQueryHandler<GetClubInvitationQuery, ClubInvitationLookupDto> clubInvitation,
    IQueryHandler<GetPasswordStatusQuery, PasswordStatusDto> passwordStatus,
    ICommandHandler<ChangePasswordCommand, AuthResponse> changePassword,
    ICommandHandler<RefreshSessionCommand, AuthResponse> refresh,
    ICommandHandler<LogoutCommand, bool> logout,
    ICommandHandler<RequestPasswordResetCommand, bool> requestPasswordReset,
    IQueryHandler<VerifyPasswordResetQuery, PasswordResetLinkDto> verifyPasswordReset,
    ICommandHandler<ResetPasswordCommand, bool> resetPassword,
    ICommandHandler<ResendVerificationCommand, VerificationEmailDto> resendVerification,
    ICommandHandler<VerifyAccountCommand, AccountVerifiedDto> verifyAccount) : IAuthRepository
{
    public Task<VerificationEmailDto> ResendVerificationAsync(CancellationToken cancellationToken = default) =>
        resendVerification.Handle(new ResendVerificationCommand(), cancellationToken);

    public Task<AccountVerifiedDto> VerifyAccountAsync(VerifyAccountCommand command, CancellationToken cancellationToken = default) =>
        verifyAccount.Handle(command, cancellationToken);

    public Task RequestPasswordResetAsync(RequestPasswordResetCommand command, CancellationToken cancellationToken = default) =>
        requestPasswordReset.Handle(command, cancellationToken);

    public Task<PasswordResetLinkDto> VerifyPasswordResetAsync(VerifyPasswordResetQuery query, CancellationToken cancellationToken = default) =>
        verifyPasswordReset.Handle(query, cancellationToken);

    public Task ResetPasswordAsync(ResetPasswordCommand command, CancellationToken cancellationToken = default) =>
        resetPassword.Handle(command, cancellationToken);

    public Task<AuthResponse> RefreshAsync(string? refreshToken, CancellationToken cancellationToken = default) =>
        refresh.Handle(new RefreshSessionCommand(refreshToken), cancellationToken);

    public Task<bool> LogoutAsync(string? refreshToken, CancellationToken cancellationToken = default) =>
        logout.Handle(new LogoutCommand(refreshToken), cancellationToken);

    public Task<PasswordStatusDto> GetPasswordStatusAsync(CancellationToken cancellationToken = default) =>
        passwordStatus.Handle(new GetPasswordStatusQuery(), cancellationToken);

    public Task<AuthResponse> ChangePasswordAsync(ChangePasswordCommand command, CancellationToken cancellationToken = default) =>
        changePassword.Handle(command, cancellationToken);

    public Task<ClubInvitationLookupDto> GetClubInvitationAsync(string code, CancellationToken cancellationToken = default) =>
        clubInvitation.Handle(new GetClubInvitationQuery(code), cancellationToken);

    public Task<SquadInviteDto> GetInviteAsync(string inviteCode, CancellationToken cancellationToken = default) =>
        getInvite.Handle(new GetInviteQuery(inviteCode), cancellationToken);

    public Task<AuthResponse> RegisterAsync(RegisterCommand command, CancellationToken cancellationToken = default) =>
        register.Handle(command, cancellationToken);

    public Task<AuthResponse> LoginAsync(LoginCommand command, CancellationToken cancellationToken = default) =>
        login.Handle(command, cancellationToken);

    public Task<AccountDto?> GetMyAccountAsync(CancellationToken cancellationToken = default) =>
        getMyAccount.Handle(new GetMyAccountQuery(), cancellationToken);

    public Task<RegistrationOptionsDto> GetRegistrationOptionsAsync(CancellationToken cancellationToken = default) =>
        registrationOptions.Handle(new GetRegistrationOptionsQuery(), cancellationToken);
}
