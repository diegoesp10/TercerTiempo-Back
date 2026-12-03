using Atilen.Application.Auth;
using Atilen.Application.Auth.ChangePassword;
using Atilen.Application.Auth.Login;
using Atilen.Application.Auth.PasswordReset;
using Atilen.Application.Auth.Verification;
using Atilen.Application.Auth.Register;
using Atilen.Application.Clubs.Invitations;
using Atilen.Application.Squads;

namespace Atilen.Repository.Auth;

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
