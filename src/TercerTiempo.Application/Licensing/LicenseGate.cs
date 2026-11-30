using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Licensing;

internal sealed class LicenseGate(
    ILicenseStore licenses,
    IClubStore clubs,
    ISquadStore squads,
    IMatchVideoStore videos,
    IMatchPassStore passes,
    IPlayerStore players,
    IUnitOfWork unitOfWork,
    ILicensingCatalog catalog,
    TimeProvider clock) : ILicenseGate
{
    private readonly Dictionary<Guid, LicenseStatus> _statusCache = [];
    private bool? _viewerLicensed;
    private bool? _accountLicensed;

    public async Task<AccountLicense> EnsureForClubAsync(Club club, CancellationToken cancellationToken)
    {
        if (await licenses.GetByClubAsync(club.Id, cancellationToken) is { } existing)
            return existing;

        // La prueba cuenta desde que el club vinculó su primer equipo, no desde la primera consulta.
        var startedAt = club.Teams.Count > 0 ? club.Teams.Min(t => t.AddedAt) : club.RegisteredAt;
        var trialDays = (await catalog.GetAsync(cancellationToken)).TrialDays;
        var license = AccountLicense.StartForClub(club.Id, DateOnly.FromDateTime(startedAt.UtcDateTime), trialDays, clock.GetUtcNow());
        licenses.Add(license);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return license;
    }

    public async Task<AccountLicense> EnsureIndividualAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken)
    {
        var existing = holder switch
        {
            LicenseHolder.Player => await licenses.GetByPlayerAsync(holderId, cancellationToken),
            LicenseHolder.Coach => await licenses.GetByCoachAsync(holderId, cancellationToken),
            _ => throw new ForbiddenException(ErrorCode.LicenseIndividualOnly),
        };
        if (existing is not null) return existing;

        // Quien ya era de la app y se queda sin club estrena su prueba el primer día que la necesita (una sola vez).
        var license = await StartIndividualTrialAsync(holder, holderId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return license;
    }

    public async Task<AccountLicense> StartIndividualTrialAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken)
    {
        var trialDays = (await catalog.GetAsync(cancellationToken)).TrialDays;
        var today = SquadAccess.Today(clock);
        var license = holder switch
        {
            LicenseHolder.Player => AccountLicense.StartForPlayer(holderId, today, trialDays, clock.GetUtcNow()),
            LicenseHolder.Coach => AccountLicense.StartForCoach(holderId, today, trialDays, clock.GetUtcNow()),
            _ => throw new ForbiddenException(ErrorCode.LicenseIndividualOnly),
        };
        licenses.Add(license);
        return license;
    }

    public async Task<bool> HasAccountLicenseAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (user.IsAdmin) return true;
        if (_accountLicensed is { } known) return known;
        _accountLicensed = await ComputeAccountLicensedAsync(user, cancellationToken);
        return _accountLicensed.Value;
    }

    // Primero la del club (club, cuerpo técnico o jugadores de un equipo con licencia); si no le cubre ninguna, la
    // individual del jugador o del entrenador.
    private async Task<bool> ComputeAccountLicensedAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) return false;
        if (await IsViewerLicensedAsync(user, cancellationToken)) return true;

        var today = SquadAccess.Today(clock);
        if (user.CoachId is { } coachId)
            return (await EnsureIndividualAsync(LicenseHolder.Coach, coachId, cancellationToken)).IsActiveOn(today);
        if (user.PlayerId is { } playerId)
            return (await EnsureIndividualAsync(LicenseHolder.Player, playerId, cancellationToken)).IsActiveOn(today);
        return false;
    }

    public async Task EnsureAccountLicenseAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        if (!await HasAccountLicenseAsync(user, cancellationToken))
            throw new ForbiddenException(ErrorCode.LicenseAccountRequired);
    }

    // Un equipo está cubierto por la licencia del club que lo tiene vinculado; sin club, no tiene licencia.
    public async Task<LicenseStatus> StatusForTeamAsync(Guid teamId, CancellationToken cancellationToken)
    {
        if (_statusCache.TryGetValue(teamId, out var cached)) return cached;

        var club = await clubs.GetByTeamAsync(teamId, cancellationToken);
        var license = club is null ? null : await EnsureForClubAsync(club, cancellationToken);
        var status = license?.StatusOn(SquadAccess.Today(clock)) ?? LicenseStatus.Expired;
        _statusCache[teamId] = status;
        return status;
    }

    // El administrador mira sin licencia propia (no es de ningún club) y sin tocar las de los equipos que mira.
    public async Task<bool> IsViewerLicensedAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (user.IsAdmin) return true;
        if (_viewerLicensed is { } known) return known;
        _viewerLicensed = await ComputeViewerLicensedAsync(user, cancellationToken);
        return _viewerLicensed.Value;
    }

    private async Task<bool> ComputeViewerLicensedAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) return false;
        var today = SquadAccess.Today(clock);

        if (user.ClubId is { } clubId && await clubs.GetByIdAsync(clubId, cancellationToken) is { } club)
            return (await EnsureForClubAsync(club, cancellationToken)).IsActiveOn(today);
        if (user.CoachId is { } coachId) return await IsCoveredByClubAsync(LicenseHolder.Coach, coachId, cancellationToken);
        if (user.PlayerId is { } playerId) return await IsCoveredByClubAsync(LicenseHolder.Player, playerId, cancellationToken);
        return false;
    }

    public async Task<bool> IsCoveredByClubAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken)
    {
        if (holder == LicenseHolder.Coach)
        {
            foreach (var squad in await squads.GetRefsByCoachAsync(holderId, SquadAccess.Today(clock), cancellationToken))
                if (await StatusForTeamAsync(squad.TeamId, cancellationToken) != LicenseStatus.Expired) return true;
            return false;
        }

        if (holder == LicenseHolder.Player && await squads.GetByPlayerAsync(holderId, cancellationToken) is { } own)
            return await StatusForTeamAsync(own.TeamId, cancellationToken) != LicenseStatus.Expired;

        return false;
    }

    public async Task<bool> CanAccessSquadAsync(Squad squad, ICurrentUser user, CancellationToken cancellationToken)
    {
        if (user.IsAdmin) return true;
        if (await StatusForTeamAsync(squad.TeamId, cancellationToken) == LicenseStatus.Expired) return false;
        if (await SquadAccess.IsInsiderAsync(squad, user, clock, clubs, cancellationToken)) return true;
        return await IsViewerLicensedAsync(user, cancellationToken);
    }

    // Con la proyección de la plantilla (equipo y si es de dentro), no con la plantilla entera: las huellas que se
    // preguntan cada pocos segundos pasan por aquí y no la necesitan.
    public async Task EnsureSquadAccessAsync(Guid squadId, ICurrentUser user, CancellationToken cancellationToken)
    {
        if (user.IsAdmin) return;
        if (await SquadAccess.AccessAsync(squads, user, squadId, clock, cancellationToken) is not { } access) return;
        if (await StatusForTeamAsync(access.TeamId, cancellationToken) == LicenseStatus.Expired)
            throw new ForbiddenException(ErrorCode.LicenseRequired);

        if (!access.IsInsider && !await IsViewerLicensedAsync(user, cancellationToken))
            throw ViewerRequired(user);
    }

    private async Task EnsureAsync(Squad squad, ICurrentUser user, CancellationToken cancellationToken)
    {
        if (user.IsAdmin) return;
        if (await StatusForTeamAsync(squad.TeamId, cancellationToken) == LicenseStatus.Expired)
            throw new ForbiddenException(ErrorCode.LicenseRequired);

        if (!await SquadAccess.IsInsiderAsync(squad, user, clock, clubs, cancellationToken) && !await IsViewerLicensedAsync(user, cancellationToken))
            throw ViewerRequired(user);
    }

    // Sin sesión no hay cuenta que pueda tener licencia: lo primero es entrar (401), no conseguir una licencia (403).
    private static CodedException ViewerRequired(ICurrentUser user) =>
        user.IsAuthenticated ? new ForbiddenException(ErrorCode.LicenseViewerRequired) : new UnauthenticatedException();

    public async Task EnsureVideoAccessAsync(Guid videoId, ICurrentUser user, CancellationToken cancellationToken)
    {
        var video = await videos.GetByIdAsync(videoId, cancellationToken);
        if (video is null) return;
        // Quien tiene un pase del partido no necesita licencia propia: la ha pagado (o se la ha dado el club). Basta la
        // licencia del equipo que lo subió.
        if (!user.IsAdmin && (await PassAccess.ForAsync(user, video.SquadId, video.MatchId, passes, cancellationToken)).Video)
        {
            if (await StatusForTeamAsync(video.TeamId, cancellationToken) == LicenseStatus.Expired)
                throw new ForbiddenException(ErrorCode.LicenseRequired);
            return;
        }
        var squad = await squads.GetByIdAsync(video.SquadId, cancellationToken);
        if (squad is null) return;
        await EnsureAsync(squad, user, cancellationToken);
    }

    public async Task EnsureTeamLicensedAsync(Guid teamId, CancellationToken cancellationToken)
    {
        if (await StatusForTeamAsync(teamId, cancellationToken) == LicenseStatus.Expired)
            throw new ForbiddenException(ErrorCode.LicenseRequired);
    }

    public async Task EnsurePlayerAccessAsync(ICurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated || user.UserId is not { } userId) return;
        var player = await players.GetByUserIdAsync(userId, cancellationToken);
        if (player is null) return;
        var squad = await squads.GetByPlayerAsync(player.Id, cancellationToken);
        if (squad is null) return;
        if (await StatusForTeamAsync(squad.TeamId, cancellationToken) == LicenseStatus.Expired)
            throw new ForbiddenException(ErrorCode.LicenseRequired);
    }
}
