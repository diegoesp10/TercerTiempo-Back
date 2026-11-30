using System.Reflection;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Matches.GetMatchPreview;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Standings;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Tests;

public class MatchPreviewAccessTests
{
    [Theory]
    [InlineData(AccountType.Coach)]
    [InlineData(AccountType.Club)]
    public async Task Coaches_and_clubs_get_past_the_access_check(AccountType account)
    {
        // Sin partido en la base: si el permiso deja pasar, lo siguiente es «partido no encontrado».
        await Assert.ThrowsAsync<NotFoundException>(() => Handler(account).Handle(new(Guid.NewGuid()), default));
    }

    [Fact]
    public async Task Players_cannot_see_the_preview_even_with_their_license()
    {
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => Handler(AccountType.Player).Handle(new(Guid.NewGuid()), default));
        Assert.Equal(TercerTiempo.Domain.Common.Errors.ErrorCode.MatchPreviewStaffOnly, error.Code);
    }

    [Fact]
    public async Task A_club_without_license_cannot_see_the_preview()
    {
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => Handler(AccountType.Club, viewerLicensed: false).Handle(new(Guid.NewGuid()), default));
        Assert.Equal(TercerTiempo.Domain.Common.Errors.ErrorCode.LicenseViewerRequired, error.Code);
    }

    // La previa solo usa lo público de la liga: el entrenador sin club la ve de cualquier partido con su licencia
    // individual, y sin ninguna licencia no la ve.
    [Fact]
    public async Task A_coach_without_club_sees_the_preview_with_the_individual_license()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Handler(AccountType.Coach, viewerLicensed: false).Handle(new(Guid.NewGuid()), default));

        var error = await Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(AccountType.Coach, viewerLicensed: false, accountLicensed: false).Handle(new(Guid.NewGuid()), default));
        Assert.Equal(TercerTiempo.Domain.Common.Errors.ErrorCode.LicenseAccountRequired, error.Code);
    }

    private static GetMatchPreviewHandler Handler(AccountType account, bool viewerLicensed = true, bool accountLicensed = true) => new(
        new User(account),
        Stub<IMatchStore>((_, _) => Task.FromResult<Match?>(null)),
        Stub<ITeamStore>((method, _) => throw new Exception($"Unexpected call: {method}")),
        Stub<IStandingStore>((method, _) => throw new Exception($"Unexpected call: {method}")),
        Stub<ICompetitionStore>((method, _) => throw new Exception($"Unexpected call: {method}")),
        Stub<IOfficialSheetStore>((method, _) => throw new Exception($"Unexpected call: {method}")),
        Stub<TercerTiempo.Application.Licensing.ILicenseGate>((method, _) => method switch
        {
            nameof(TercerTiempo.Application.Licensing.ILicenseGate.IsViewerLicensedAsync) => Task.FromResult(viewerLicensed),
            nameof(TercerTiempo.Application.Licensing.ILicenseGate.HasAccountLicenseAsync) => Task.FromResult(accountLicensed),
            _ => throw new Exception($"Unexpected call: {method}"),
        }));

    private sealed record User(AccountType Account) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public AccountType? AccountType => Account;
        public Guid? UserId => Guid.NewGuid();
        public Guid? PlayerId => Account == Abstractions.Identity.AccountType.Player ? Guid.NewGuid() : null;
        public Guid? CoachId => Account == Abstractions.Identity.AccountType.Coach ? Guid.NewGuid() : null;
        public Guid? ClubId => Account == Abstractions.Identity.AccountType.Club ? Guid.NewGuid() : null;
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var result = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)result).Call = call;
        return result;
    }
}
