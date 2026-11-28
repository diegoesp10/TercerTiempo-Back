using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth.GetMyAccount;
using TercerTiempo.Application.Presence;

namespace TercerTiempo.Application.Tests;

// La web comprueba la sesión guardada en el navegador y manda su latido sin un 401 en la consola: sin una sesión de cuenta
// que valga (sin token, caducado, de antes de cambiar la contraseña o el del administrador) la respuesta es «no hay».
public class SessionCheckTests
{
    [Fact]
    public async Task Without_an_account_session_there_is_no_account_and_it_is_not_an_error()
    {
        Assert.Null(await new GetMyAccountHandler(new Anonymous(), null!).Handle(new GetMyAccountQuery(), default));
        Assert.Null(await new GetMyAccountHandler(new Admin(), null!).Handle(new GetMyAccountQuery(), default));
    }

    [Fact]
    public async Task Without_an_account_session_the_heartbeat_records_nothing_and_ending_it_does_nothing()
    {
        var board = new PresenceBoard(TimeProvider.System);

        Assert.False(await new RecordPresenceHandler(new Anonymous(), board, null!, null!, null!, null!, null!, TimeProvider.System)
            .Handle(new RecordPresenceCommand("/", "Mozilla/5.0"), default));
        Assert.False(await new EndPresenceHandler(new Anonymous(), board).Handle(new EndPresenceCommand(), default));
        Assert.Empty(board.Overview(null).Sessions);
    }

    private sealed record Anonymous : ICurrentUser
    {
        public bool IsAuthenticated => false;
        public Guid? UserId => null;
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
    }

    private sealed record Admin : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => Guid.NewGuid();
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
        public bool IsAdmin => true;
    }
}
