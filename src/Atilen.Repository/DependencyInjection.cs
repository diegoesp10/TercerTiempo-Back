using Microsoft.Extensions.DependencyInjection;
using Atilen.Repository.Admin;
using Atilen.Repository.Auth;
using Atilen.Repository.Clubs;
using Atilen.Repository.Coaches;
using Atilen.Repository.Competitions;
using Atilen.Repository.Matches;
using Atilen.Repository.Players;
using Atilen.Repository.Squads;
using Atilen.Repository.Stats;
using Atilen.Repository.Teams;
using Atilen.Repository.Videos;

namespace Atilen.Repository;

public static class DependencyInjection
{
    public static IServiceCollection AddRepositoryLayer(this IServiceCollection services)
    {
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<Search.ISearchRepository, Search.SearchRepository>();
        services.AddScoped<IPlayersRepository, PlayersRepository>();
        services.AddScoped<ICoachesRepository, CoachesRepository>();
        services.AddScoped<IClubsRepository, ClubsRepository>();
        services.AddScoped<ISquadsRepository, SquadsRepository>();
        services.AddScoped<ICompetitionsRepository, CompetitionsRepository>();
        services.AddScoped<ITeamsRepository, TeamsRepository>();
        services.AddScoped<IMatchesRepository, MatchesRepository>();
        services.AddScoped<IVideosRepository, VideosRepository>();
        services.AddScoped<IVideoAdminRepository, VideoAdminRepository>();
        services.AddScoped<IVideoAnalysisRepository, VideoAnalysisRepository>();
        services.AddScoped<Passes.IPassesRepository, Passes.PassesRepository>();
        services.AddScoped<Attendance.IAttendanceRepository, Attendance.AttendanceRepository>();
        services.AddScoped<Reschedules.IReschedulesRepository, Reschedules.ReschedulesRepository>();
        services.AddScoped<IStatsRepository, StatsRepository>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        services.AddScoped<Privacy.IPrivacyRepository, Privacy.PrivacyRepository>();
        services.AddScoped<Licensing.ILicensingRepository, Licensing.LicensingRepository>();
        services.AddScoped<Alerts.IAlertsRepository, Alerts.AlertsRepository>();
        services.AddScoped<Push.IPushRepository, Push.PushRepository>();
        services.AddScoped<Referees.IRefereesRepository, Referees.RefereesRepository>();
        services.AddScoped<Moderation.IModerationRepository, Moderation.ModerationRepository>();
        services.AddScoped<Presence.IPresenceRepository, Presence.PresenceRepository>();
        services.AddScoped<Trainings.ITrainingsRepository, Trainings.TrainingsRepository>();
        services.AddScoped<Personal.IPersonalRepository, Personal.PersonalRepository>();

        return services;
    }
}
