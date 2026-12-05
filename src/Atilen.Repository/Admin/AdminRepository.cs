using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Admin;
using Atilen.Application.Clubs.Invitations;
using Atilen.Application.Jobs;
using Atilen.Application.Teams.ImportCrest;
using Atilen.Application.Abstractions.RealData;
using Microsoft.Extensions.DependencyInjection;

namespace Atilen.Repository.Admin;

internal sealed class AdminRepository(
    ICommandHandler<AdminLoginCommand, AdminAuthResponse> login,
    ICommandHandler<AdminVerifyMfaCommand, AdminAuthResponse> verifyMfa,
    IQueryHandler<GetJobsOverviewQuery, JobsOverviewDto> jobs,
    ICommandHandler<RunJobCommand, JobDto> runJob,
    ICommandHandler<ReviewJobRunsCommand, JobRunsReviewedDto> reviewJobRuns,
    ICommandHandler<DeleteJobRunCommand, bool> deleteJobRun,
    IQueryHandler<Atilen.Application.Privacy.GetAnalyticsReportQuery, Atilen.Application.Privacy.AnalyticsReportDto> analytics,
    IQueryHandler<Atilen.Application.Privacy.GetAdminCookiePolicyQuery, Atilen.Application.Privacy.AdminCookiePolicyDto> cookiePolicy,
    ICommandHandler<Atilen.Application.Privacy.UpsertCookieCommand, Atilen.Application.Privacy.AdminCookiePolicyDto> upsertCookie,
    ICommandHandler<Atilen.Application.Privacy.DeleteCookieCommand, Atilen.Application.Privacy.AdminCookiePolicyDto> deleteCookie,
    ICommandHandler<Atilen.Application.Privacy.PublishCookiePolicyCommand, Atilen.Application.Privacy.AdminCookiePolicyDto> publishCookies,
    IQueryHandler<Atilen.Application.Squads.Injuries.ListAdminInjuryTypesQuery, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> injuryTypes,
    ICommandHandler<Atilen.Application.Squads.Injuries.SaveInjuryTypeCommand, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> saveInjuryType,
    ICommandHandler<Atilen.Application.Squads.Injuries.DeleteInjuryTypeCommand, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> deleteInjuryType,
    IQueryHandler<Atilen.Application.Squads.Injuries.ListAdminBodySitesQuery, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> bodySites,
    ICommandHandler<Atilen.Application.Squads.Injuries.SaveBodySiteCommand, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> saveBodySite,
    ICommandHandler<Atilen.Application.Squads.Injuries.DeleteBodySiteCommand, IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> deleteBodySite,
    IRealData realData,
    IQueryHandler<Atilen.Application.Presence.GetPresenceQuery, Atilen.Application.Presence.PresenceOverviewDto> presence,
    IQueryHandler<Atilen.Application.Licensing.ListPaymentEventsQuery, IReadOnlyList<Atilen.Application.Licensing.PaymentEventDto>> paymentEvents,
    ICommandHandler<Atilen.Application.Licensing.RetryPaymentEventCommand, bool> retryPaymentEvent,
    ICommandHandler<Atilen.Application.Licensing.SimulateLicenseEventCommand, string> simulateLicenseEvent,
    IQueryHandler<GetLicensesOverviewQuery, LicensesOverviewDto> licenses,
    IQueryHandler<GetLicensingSettingsQuery, LicensingSettingsDto> licensingSettings,
    ICommandHandler<UpdateLicensingSettingsCommand, LicensingSettingsDto> updateLicensingSettings,
    IQueryHandler<ListClubInvitationsQuery, IReadOnlyList<ClubInvitationDto>> listInvitations,
    IQueryHandler<SearchInvitationClubsQuery, IReadOnlyList<InvitationClubDto>> searchInvitationClubs,
    ICommandHandler<CreateClubInvitationCommand, ClubInvitationDto> createInvitation,
    ICommandHandler<RevokeClubInvitationCommand, ClubInvitationDto> revokeInvitation,
    IQueryHandler<Atilen.Application.Clubs.Verification.ListAdminClubsQuery, IReadOnlyList<Atilen.Application.Clubs.Verification.AdminClubDto>> listClubs,
    ICommandHandler<Atilen.Application.Clubs.Verification.SendClubVerificationEmailCommand, Atilen.Application.Auth.Verification.VerificationEmailDto> sendClubVerificationEmail,
    IQueryHandler<GetEmailSetupQuery, Atilen.Application.Abstractions.Email.EmailSetupDto> emailSetup,
    ICommandHandler<SendTestEmailsCommand, EmailTestDto> sendTestEmails) : IAdminRepository
{
    public Task<Atilen.Application.Abstractions.Email.EmailSetupDto> GetEmailSetupAsync(CancellationToken cancellationToken = default) =>
        emailSetup.Handle(new GetEmailSetupQuery(), cancellationToken);

    public Task<EmailTestDto> SendTestEmailsAsync(SendTestEmailsCommand command, CancellationToken cancellationToken = default) =>
        sendTestEmails.Handle(command, cancellationToken);

    public Task<AdminAuthResponse> LoginAsync(AdminLoginCommand command, CancellationToken cancellationToken = default) =>
        login.Handle(command, cancellationToken);

    public Task<AdminAuthResponse> VerifyMfaAsync(AdminVerifyMfaCommand command, CancellationToken cancellationToken = default) =>
        verifyMfa.Handle(command, cancellationToken);

    public Task<JobsOverviewDto> GetJobsAsync(string? provider, int? requests, CancellationToken cancellationToken = default) =>
        jobs.Handle(new GetJobsOverviewQuery(provider, requests ?? 200), cancellationToken);

    public Task<JobDto> RunJobAsync(string job, CancellationToken cancellationToken = default) =>
        runJob.Handle(new RunJobCommand(job), cancellationToken);

    public Task<JobRunsReviewedDto> ReviewJobRunsAsync(ReviewJobRunsCommand command, CancellationToken cancellationToken = default) =>
        reviewJobRuns.Handle(command, cancellationToken);

    public Task DeleteJobRunAsync(Guid runId, CancellationToken cancellationToken = default) =>
        deleteJobRun.Handle(new DeleteJobRunCommand(runId), cancellationToken);

    public Task<Atilen.Application.Presence.PresenceOverviewDto> GetPresenceAsync(string? query, CancellationToken cancellationToken = default) =>
        presence.Handle(new Atilen.Application.Presence.GetPresenceQuery(query), cancellationToken);

    // Los ajustes de la pasada de las ligas, la cola de actas, la temporada en curso y los escudos son datos reales: van a
    // la base compartida (IRealData) y lo que cambia se copia enseguida a la de este entorno.
    public Task<FootballSyncSettingsDto> GetFootballSyncSettingsAsync(CancellationToken cancellationToken = default) =>
        realData.RunAsync(sp => sp.GetRequiredService<IQueryHandler<GetFootballSyncSettingsQuery, FootballSyncSettingsDto>>()
            .Handle(new GetFootballSyncSettingsQuery(), cancellationToken));

    public Task<FootballSyncSettingsDto> UpdateFootballSyncSettingsAsync(UpdateFootballSyncSettingsCommand command, CancellationToken cancellationToken = default) =>
        realData.RunAsync(sp => sp.GetRequiredService<ICommandHandler<UpdateFootballSyncSettingsCommand, FootballSyncSettingsDto>>()
            .Handle(command, cancellationToken));

    public Task<JobDto> RunFootballSyncAsync(RunFootballSyncCommand command, CancellationToken cancellationToken = default) =>
        realData.RunAsync(sp => sp.GetRequiredService<ICommandHandler<RunFootballSyncCommand, JobDto>>().Handle(command, cancellationToken));

    public Task<LiveDownloadsDto> GetLiveDownloadsAsync(CancellationToken cancellationToken = default) =>
        realData.RunAsync(sp => sp.GetRequiredService<IQueryHandler<GetLiveDownloadsQuery, LiveDownloadsDto>>()
            .Handle(new GetLiveDownloadsQuery(), cancellationToken));

    public Task<int> CancelSheetDownloadsAsync(bool onlyFinished, CancellationToken cancellationToken = default) =>
        realData.RunAsync(sp => sp.GetRequiredService<ICommandHandler<Atilen.Application.OfficialSheets.CancelSheetDownloadsCommand, int>>()
            .Handle(new Atilen.Application.OfficialSheets.CancelSheetDownloadsCommand(onlyFinished), cancellationToken));

    public async Task<IReadOnlyList<Atilen.Application.Seasons.SeasonYearDto>> SetCurrentSeasonAsync(Guid seasonYearId, CancellationToken cancellationToken = default)
    {
        var seasons = await realData.RunAsync(sp => sp
            .GetRequiredService<ICommandHandler<Atilen.Application.Seasons.SetCurrentSeasonCommand, IReadOnlyList<Atilen.Application.Seasons.SeasonYearDto>>>()
            .Handle(new Atilen.Application.Seasons.SetCurrentSeasonCommand(seasonYearId), cancellationToken));
        realData.RequestCopy();
        return seasons;
    }

    public Task<Atilen.Application.Privacy.AnalyticsReportDto> GetAnalyticsAsync(Atilen.Application.Privacy.GetAnalyticsReportQuery query, CancellationToken cancellationToken = default) =>
        analytics.Handle(query, cancellationToken);

    public Task<Atilen.Application.Privacy.AdminCookiePolicyDto> GetCookiePolicyAsync(CancellationToken cancellationToken = default) =>
        cookiePolicy.Handle(new Atilen.Application.Privacy.GetAdminCookiePolicyQuery(), cancellationToken);

    public Task<Atilen.Application.Privacy.AdminCookiePolicyDto> UpsertCookieAsync(Atilen.Application.Privacy.UpsertCookieCommand command, CancellationToken cancellationToken = default) =>
        upsertCookie.Handle(command, cancellationToken);

    public Task<Atilen.Application.Privacy.AdminCookiePolicyDto> DeleteCookieAsync(Guid id, CancellationToken cancellationToken = default) =>
        deleteCookie.Handle(new Atilen.Application.Privacy.DeleteCookieCommand(id), cancellationToken);

    public Task<Atilen.Application.Privacy.AdminCookiePolicyDto> PublishCookiePolicyAsync(Atilen.Application.Privacy.PublishCookiePolicyCommand command, CancellationToken cancellationToken = default) =>
        publishCookies.Handle(command, cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> GetInjuryTypesAsync(CancellationToken cancellationToken = default) =>
        injuryTypes.Handle(new Atilen.Application.Squads.Injuries.ListAdminInjuryTypesQuery(), cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> SaveInjuryTypeAsync(Atilen.Application.Squads.Injuries.SaveInjuryTypeCommand command, CancellationToken cancellationToken = default) =>
        saveInjuryType.Handle(command, cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminInjuryTypeDto>> DeleteInjuryTypeAsync(string code, CancellationToken cancellationToken = default) =>
        deleteInjuryType.Handle(new Atilen.Application.Squads.Injuries.DeleteInjuryTypeCommand(code), cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> GetBodySitesAsync(CancellationToken cancellationToken = default) =>
        bodySites.Handle(new Atilen.Application.Squads.Injuries.ListAdminBodySitesQuery(), cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> SaveBodySiteAsync(Atilen.Application.Squads.Injuries.SaveBodySiteCommand command, CancellationToken cancellationToken = default) =>
        saveBodySite.Handle(command, cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Squads.Injuries.AdminBodySiteDto>> DeleteBodySiteAsync(string code, CancellationToken cancellationToken = default) =>
        deleteBodySite.Handle(new Atilen.Application.Squads.Injuries.DeleteBodySiteCommand(code), cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Licensing.PaymentEventDto>> GetPaymentEventsAsync(Guid? licenseId, int? max, CancellationToken cancellationToken = default) =>
        paymentEvents.Handle(new Atilen.Application.Licensing.ListPaymentEventsQuery(licenseId, max ?? 100), cancellationToken);

    public Task<bool> RetryPaymentEventAsync(Guid id, CancellationToken cancellationToken = default) =>
        retryPaymentEvent.Handle(new Atilen.Application.Licensing.RetryPaymentEventCommand(id), cancellationToken);

    public Task<string> SimulateLicenseEventAsync(Guid licenseId, Atilen.Application.Licensing.SimulatedLicenseEvent kind, CancellationToken cancellationToken = default) =>
        simulateLicenseEvent.Handle(new Atilen.Application.Licensing.SimulateLicenseEventCommand(licenseId, kind), cancellationToken);

    public Task<LicensesOverviewDto> GetLicensesAsync(CancellationToken cancellationToken = default) =>
        licenses.Handle(new GetLicensesOverviewQuery(), cancellationToken);

    public Task<LicensingSettingsDto> GetLicensingSettingsAsync(CancellationToken cancellationToken = default) =>
        licensingSettings.Handle(new GetLicensingSettingsQuery(), cancellationToken);

    public Task<LicensingSettingsDto> UpdateLicensingSettingsAsync(UpdateLicensingSettingsCommand command, CancellationToken cancellationToken = default) =>
        updateLicensingSettings.Handle(command, cancellationToken);

    public Task<IReadOnlyList<ClubInvitationDto>> GetClubInvitationsAsync(CancellationToken cancellationToken = default) =>
        listInvitations.Handle(new ListClubInvitationsQuery(), cancellationToken);

    public Task<IReadOnlyList<InvitationClubDto>> SearchInvitationClubsAsync(string? query, CancellationToken cancellationToken = default) =>
        searchInvitationClubs.Handle(new SearchInvitationClubsQuery(query), cancellationToken);

    public Task<ClubInvitationDto> CreateClubInvitationAsync(CreateClubInvitationCommand command, CancellationToken cancellationToken = default) =>
        createInvitation.Handle(command, cancellationToken);

    public Task<ClubInvitationDto> RevokeClubInvitationAsync(Guid id, CancellationToken cancellationToken = default) =>
        revokeInvitation.Handle(new RevokeClubInvitationCommand(id), cancellationToken);

    public Task<IReadOnlyList<Atilen.Application.Clubs.Verification.AdminClubDto>> GetClubsAsync(CancellationToken cancellationToken = default) =>
        listClubs.Handle(new Atilen.Application.Clubs.Verification.ListAdminClubsQuery(), cancellationToken);

    public Task<Atilen.Application.Auth.Verification.VerificationEmailDto> SendClubVerificationEmailAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        sendClubVerificationEmail.Handle(new Atilen.Application.Clubs.Verification.SendClubVerificationEmailCommand(clubId), cancellationToken);

    public async Task<TeamCrestImportDto> ImportTeamCrestAsync(Guid teamId, string url, CancellationToken cancellationToken = default)
    {
        var crest = await realData.RunAsync(sp => sp.GetRequiredService<ICommandHandler<ImportTeamCrestCommand, TeamCrestImportDto>>()
            .Handle(new ImportTeamCrestCommand(teamId, url), cancellationToken));
        realData.RequestCopy();
        return crest;
    }
}

public sealed record ImportCrestRequest(string Url);
