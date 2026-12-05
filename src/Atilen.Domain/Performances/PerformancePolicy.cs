using Atilen.Domain.Common;
using Atilen.Domain.Matches;
using Atilen.Domain.Squads;
using Atilen.Domain.Common.Errors;

namespace Atilen.Domain.Performances;

public static class PerformancePolicy
{
    public static void EnsureCanRecord(Squad squad, SquadEditor editor, Match match, DateOnly today)
    {
        if (!editor.CanEdit(squad, today))
            throw new DomainException(ErrorCode.SheetStaffOnly);

        if (match.SeasonId != squad.SeasonId)
            throw new DomainException(ErrorCode.SheetMatchOtherSeason);

        if (!match.Involves(squad.TeamId))
            throw new DomainException(ErrorCode.SheetTeamNotInvolved);

        if (match.Status != MatchStatus.Played)
            throw new DomainException(ErrorCode.SheetMatchNotPlayed);
    }
}
