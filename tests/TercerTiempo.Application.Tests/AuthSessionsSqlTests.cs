using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Infrastructure.Identity;
using TercerTiempo.Infrastructure.Persistence;

namespace TercerTiempo.Application.Tests;

public class AuthSessionsSqlTests
{
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [LocalSqlFact]
    public async Task A_session_renews_with_a_new_token_each_time_and_closes_when_an_old_one_comes_back()
    {
        // Base creada solo para esta prueba; nunca usa ni borra la base de desarrollo.
        var database = $"TercerTiempo_AuthSessions_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(
            $"Server=localhost;Database={database};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10").Options;
        await using var db = new AppDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = "pelayo@example.com",
                NormalizedUserName = "PELAYO@EXAMPLE.COM",
                Email = "pelayo@example.com",
                NormalizedEmail = "PELAYO@EXAMPLE.COM",
                SecurityStamp = "sello-1",
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var clock = new ManualClock(new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero));
            var settings = new JwtOptions { Key = new string('k', 40), RefreshDays = 30, SessionHours = 12, RefreshMaxDays = 90, RefreshGraceSeconds = 30, MaxSessionsPerUser = 2 };
            var sessions = new AuthSessions(db, Options.Create(settings), clock, NullLogger<AuthSessions>.Instance);

            // Mantener la sesión: la cookie dura 30 días y cada renovación da otra y alarga el plazo.
            var opened = await sessions.OpenAsync(user.Id, persistent: true, default);
            Assert.True(opened.Refresh.Persistent);
            Assert.Equal(clock.Now.AddDays(30), opened.Refresh.ExpiresAt);

            clock.Now = clock.Now.AddDays(10);
            var renewed = await sessions.RenewAsync(opened.Refresh.Token, default);
            Assert.NotNull(renewed);
            Assert.Equal(opened.SessionId, renewed.SessionId);
            Assert.Equal("pelayo@example.com", renewed.Email);
            Assert.NotNull(renewed.Refresh);
            Assert.NotEqual(opened.Refresh.Token, renewed.Refresh.Token);
            Assert.Equal(clock.Now.AddDays(30), renewed.Refresh.ExpiresAt);

            // Otra pestaña con el token de antes en el mismo momento: vale, pero sin cookie nueva.
            clock.Now = clock.Now.AddSeconds(5);
            var sameMoment = await sessions.RenewAsync(opened.Refresh.Token, default);
            Assert.NotNull(sameMoment);
            Assert.Null(sameMoment.Refresh);

            // El de antes pasado el margen: alguien lo ha copiado y la sesión entera se cierra, también para el bueno.
            clock.Now = clock.Now.AddMinutes(1);
            Assert.Null(await sessions.RenewAsync(opened.Refresh.Token, default));
            Assert.Null(await sessions.RenewAsync(renewed.Refresh.Token, default));
            Assert.Null(await sessions.RenewAsync("un-token-inventado", default));
            Assert.Equal("reused", await db.Set<AuthSession>().AsNoTracking().Where(s => s.Id == opened.SessionId).Select(s => s.RevokedReason).SingleAsync());

            // Sin mantenerla: sin caducidad en la cookie y fuera tras 12 horas sin usarla.
            var browser = await sessions.OpenAsync(user.Id, persistent: false, default);
            Assert.False(await sessions.IsPersistentAsync(browser.SessionId, default));
            clock.Now = clock.Now.AddHours(11);
            var stillOpen = await sessions.RenewAsync(browser.Refresh.Token, default);
            Assert.NotNull(stillOpen?.Refresh);
            clock.Now = clock.Now.AddHours(13);
            Assert.Null(await sessions.RenewAsync(stillOpen.Refresh.Token, default));

            // Ninguna pasa del tope aunque se use a diario.
            var daily = await sessions.OpenAsync(user.Id, persistent: true, default);
            var token = daily.Refresh.Token;
            for (var day = 0; day < 89; day++)
            {
                clock.Now = clock.Now.AddDays(1);
                token = (await sessions.RenewAsync(token, default))!.Refresh!.Token;
            }
            clock.Now = clock.Now.AddDays(1).AddMinutes(1);
            Assert.Null(await sessions.RenewAsync(token, default));

            // Al pasar del tope de sesiones abiertas (2) se cierra la que lleva más sin usarse.
            var first = await sessions.OpenAsync(user.Id, persistent: true, default);
            clock.Now = clock.Now.AddMinutes(1);
            var second = await sessions.OpenAsync(user.Id, persistent: true, default);
            clock.Now = clock.Now.AddMinutes(1);
            var third = await sessions.OpenAsync(user.Id, persistent: true, default);
            Assert.Null(await sessions.RenewAsync(first.Refresh.Token, default));
            var secondRenewed = await sessions.RenewAsync(second.Refresh.Token, default);
            Assert.NotNull(secondRenewed);

            // «Salir» la cierra en el servidor.
            await sessions.CloseAsync(third.Refresh.Token, null, default);
            Assert.Null(await sessions.RenewAsync(third.Refresh.Token, default));

            // Otra contraseña: lo abierto antes deja de renovarse.
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(set => set.SetProperty(u => u.SecurityStamp, "sello-2"));
            Assert.Null(await sessions.RenewAsync(secondRenewed.Refresh!.Token, default));

            // Y al cambiarla se cierran todas: también una abierta con el sello nuevo.
            var after = await sessions.OpenAsync(user.Id, persistent: true, default);
            await sessions.CloseAllAsync(user.Id, SessionsClosedBy.PasswordChange, default);
            Assert.Null(await sessions.RenewAsync(after.Refresh.Token, default));

            // Lo cerrado hace más de una semana se borra al abrir otra; nunca se guarda el token, solo su huella.
            Assert.False(await db.Set<AuthSession>().AnyAsync(s => s.Id == opened.SessionId));
            var reasons = await db.Set<AuthSession>().AsNoTracking().Select(s => s.RevokedReason).ToListAsync();
            Assert.Contains("too-many", reasons);
            Assert.Contains("logout", reasons);
            Assert.Contains("password", reasons);
            Assert.DoesNotContain(await db.Set<AuthSession>().AsNoTracking().Select(s => s.TokenHash).ToListAsync(),
                hash => hash == opened.Refresh.Token || hash == after.Refresh.Token);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
