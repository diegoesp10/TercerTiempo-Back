using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.ChangePassword;
using TercerTiempo.Application.Auth.Login;
using TercerTiempo.Application.Auth.PasswordReset;
using TercerTiempo.Application.Auth.Verification;
using TercerTiempo.Application.Auth.Register;
using TercerTiempo.Application.Clubs.Invitations;
using TercerTiempo.Application.Squads;

namespace TercerTiempo.Repository.Auth;

public interface IAuthRepository
{
    Task<SquadInviteDto> GetInviteAsync(string inviteCode, CancellationToken cancellationToken = default);
    Task<AuthResponse> RegisterAsync(RegisterCommand command, CancellationToken cancellationToken = default);
    Task<AuthResponse> LoginAsync(LoginCommand command, CancellationToken cancellationToken = default);
    Task<AccountDto?> GetMyAccountAsync(CancellationToken cancellationToken = default);
    Task<RegistrationOptionsDto> GetRegistrationOptionsAsync(CancellationToken cancellationToken = default);
    Task<ClubInvitationLookupDto> GetClubInvitationAsync(string code, CancellationToken cancellationToken = default);
    Task<PasswordStatusDto> GetPasswordStatusAsync(CancellationToken cancellationToken = default);
    Task<AuthResponse> ChangePasswordAsync(ChangePasswordCommand command, CancellationToken cancellationToken = default);
    Task<AuthResponse> RefreshAsync(string? refreshToken, CancellationToken cancellationToken = default);
    Task<bool> LogoutAsync(string? refreshToken, CancellationToken cancellationToken = default);
    Task RequestPasswordResetAsync(RequestPasswordResetCommand command, CancellationToken cancellationToken = default);
    Task<PasswordResetLinkDto> VerifyPasswordResetAsync(VerifyPasswordResetQuery query, CancellationToken cancellationToken = default);
    Task ResetPasswordAsync(ResetPasswordCommand command, CancellationToken cancellationToken = default);
    Task<VerificationEmailDto> ResendVerificationAsync(CancellationToken cancellationToken = default);
    Task<AccountVerifiedDto> VerifyAccountAsync(VerifyAccountCommand command, CancellationToken cancellationToken = default);
}
