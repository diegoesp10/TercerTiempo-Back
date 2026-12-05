using Atilen.Application.Admin;
using Atilen.Application.Clubs.Invitations;
using Atilen.Application.Jobs;
using Atilen.Application.Teams.ImportCrest;

namespace Atilen.Repository.Admin;

public interface IAdminRepository
{
    Task<AdminAuthResponse> LoginAsync(AdminLoginCommand command, CancellationToken cancellationToken = default);
    Task<AdminAuthResponse> VerifyMfaAsync(AdminVerifyMfaCommand command, CancellationToken cancellationToken = default);
    Task<JobsOverviewDto> GetJobsAsync(string? provider, int? requests, CancellationToken cancellationToken = default);
    Task<JobDto> RunJobAsync(string job, CancellationToken cancellationToken = default);
    Task<JobRunsReviewedDto> ReviewJobRunsAsync(ReviewJobRunsCommand command, CancellationToken cancellationToken = default);
    Task DeleteJobRunAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<LicensesOverviewDto> GetLicensesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Licensing.PaymentEventDto>> GetPaymentEventsAsync(Guid? licenseId, int? max, CancellationToken cancellationToken = default);
    Task<bool> RetryPaymentEventAsync(Guid id, CancellationToken cancellationToken = default);
    Task<string> SimulateLicenseEventAsync(Guid licenseId, Atilen.Application.Licensing.SimulatedLicenseEvent kind, CancellationToken cancellationToken = default);
    Task<LicensingSettingsDto> GetLicensingSettingsAsync(CancellationToken cancellationToken = default);
    Task<Atilen.Application.Abstractions.Email.EmailSetupDto> GetEmailSetupAsync(CancellationToken cancellationToken = default);
    Task<EmailTestDto> SendTestEmailsAsync(SendTestEmailsCommand command, CancellationToken cancellationToken = default);
    Task<Atilen.Application.Privacy.AnalyticsReportDto> GetAnalyticsAsync(Atilen.Application.Privacy.GetAnalyticsReportQuery query, CancellationToken cancellationToken = default);
    Task<Atilen.Application.Privacy.AdminCookiePolicyDto> GetCookiePolicyAsync(CancellationToken cancellationToken = default);
    Task<Atilen.Application.Privacy.AdminCookiePolicyDto> UpsertCookieAsync(Atilen.Application.Privacy.UpsertCookieCommand command, CancellationToken cancellationToken = default);
    Task<Atilen.Application.Privacy.AdminCookiePolicyDto> DeleteCookieAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Atilen.Application.Privacy.AdminCookiePolicyDto> PublishCookiePolicyAsync(Atilen.Application.Privacy.PublishCookiePolicyCommand command, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> GetInjuryTypesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> SaveInjuryTypeAsync(Atilen.Application.Squads.Injuries.SaveInjuryTypeCommand command, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> DeleteInjuryTypeAsync(string code, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> GetBodySitesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> SaveBodySiteAsync(Atilen.Application.Squads.Injuries.SaveBodySiteCommand command, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> DeleteBodySiteAsync(string code, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Atilen.Application.Seasons.SeasonYearDto>> SetCurrentSeasonAsync(Guid seasonYearId, CancellationToken cancellationToken = default);
    Task<FootballSyncSettingsDto> GetFootballSyncSettingsAsync(CancellationToken cancellationToken = default);
    Task<FootballSyncSettingsDto> UpdateFootballSyncSettingsAsync(UpdateFootballSyncSettingsCommand command, CancellationToken cancellationToken = default);
    Task<JobDto> RunFootballSyncAsync(RunFootballSyncCommand command, CancellationToken cancellationToken = default);
    Task<LiveDownloadsDto> GetLiveDownloadsAsync(CancellationToken cancellationToken = default);
    Task<Atilen.Application.Presence.PresenceOverviewDto> GetPresenceAsync(string? query, CancellationToken cancellationToken = default);
    Task<int> CancelSheetDownloadsAsync(bool onlyFinished, CancellationToken cancellationToken = default);
    Task<LicensingSettingsDto> UpdateLicensingSettingsAsync(UpdateLicensingSettingsCommand command, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubInvitationDto>> GetClubInvitationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InvitationClubDto>> SearchInvitationClubsAsync(string? query, CancellationToken cancellationToken = default);
    Task<ClubInvitationDto> CreateClubInvitationAsync(CreateClubInvitationCommand command, CancellationToken cancellationToken = default);
    Task<ClubInvitationDto> RevokeClubInvitationAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Atilen.Application.Clubs.Verification.AdminClubDto>> GetClubsAsync(CancellationToken cancellationToken = default);

    Task<Atilen.Application.Auth.Verification.VerificationEmailDto> SendClubVerificationEmailAsync(Guid clubId, CancellationToken cancellationToken = default);
    Task<TeamCrestImportDto> ImportTeamCrestAsync(Guid teamId, string url, CancellationToken cancellationToken = default);
}
