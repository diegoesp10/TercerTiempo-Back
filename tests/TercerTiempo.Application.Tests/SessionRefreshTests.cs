using System.Text.Json;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.Sessions;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Tests;

// La sesión se renueva con la cookie y «Salir» la cierra en el servidor; lo que la renueva nunca sale en el cuerpo.
public class SessionRefreshTests
{
    [Fact]
    public void The_refresh_token_never_goes_in_the_json_body()
    {
        var response = new AuthResponse("acceso", DateTimeOffset.UnixEpoch, new AccountDto(AccountType.Player, null, null, null),
            new RefreshCredential("secreto-de-la-cookie", DateTimeOffset.UnixEpoch, true));

        var json = JsonSerializer.Serialize(response, JsonSerializerOptions.Web);

        Assert.Contains("acceso", json);
        Assert.DoesNotContain("secreto-de-la-cookie", json);
        Assert.DoesNotContain("refresh", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("un-token-que-no-existe")]
    public async Task Without_a_valid_cookie_the_session_has_expired(string? token)
    {
        var handler = new RefreshSessionHandler(new TestAuthSessions(), null!, null!, null!);

        var error = await Assert.ThrowsAsync<InvalidCredentialsException>(() => handler.Handle(new RefreshSessionCommand(token), default));
        Assert.Equal(ErrorCode.AuthSessionExpired, error.Code);
    }

    [Fact]
    public async Task Logging_out_closes_the_session_of_the_cookie_or_else_the_one_of_the_access_token()
    {
        var sessions = new TestAuthSessions();
        var userId = Guid.NewGuid();
        var byCookie = await sessions.OpenAsync(userId, true, default);
        var byToken = await sessions.OpenAsync(userId, false, default);
        var untouched = await sessions.OpenAsync(userId, true, default);

        Assert.False(await new LogoutHandler(sessions, new Account(null)).Handle(new LogoutCommand(null), default));

        Assert.True(await new LogoutHandler(sessions, new Account(null)).Handle(new LogoutCommand(byCookie.Refresh.Token), default));
        Assert.True(await new LogoutHandler(sessions, new Account(byToken.SessionId.ToString())).Handle(new LogoutCommand(null), default));

        Assert.False(sessions.All[byCookie.SessionId].Open);
        Assert.False(sessions.All[byToken.SessionId].Open);
        Assert.True(sessions.All[untouched.SessionId].Open);
        Assert.Null(await sessions.RenewAsync(byCookie.Refresh.Token, default));
    }

    private sealed record Account(string? SessionId) : ICurrentUser
    {
        public bool IsAuthenticated => SessionId is not null;
        public Guid? UserId => null;
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
    }
}
