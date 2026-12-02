using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Push;
using TercerTiempo.Infrastructure.Alerts;
using TercerTiempo.Infrastructure.Identity;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Push;

namespace TercerTiempo.Application.Tests;

public class PushQueueSqlTests
{
    [LocalSqlFact]
    public async Task Each_alert_is_claimed_once_and_reaches_the_devices_of_the_account_behind_its_recipient()
    {
        // Base creada solo para esta prueba; nunca usa ni borra la base de desarrollo.
        var database = $"TercerTiempo_PushQueue_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(
            $"Server=localhost;Database={database};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10").Options;
        await using var db = new AppDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var now = DateTimeOffset.UtcNow;
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(), UserName = "pelayo@example.org", NormalizedUserName = "PELAYO@EXAMPLE.ORG",
                Email = "pelayo@example.org", NormalizedEmail = "PELAYO@EXAMPLE.ORG", SecurityStamp = Guid.NewGuid().ToString("N"),
            };
            db.Users.Add(user);
            var player = Player.Register(user.Id, "Pelayo", Position.Forward, null, now);
            var other = Player.Register(Guid.NewGuid(), "Xuan", Position.Defender, null, now);
            db.AddRange(player, other);
            await db.SaveChangesAsync();

            using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var q = ecdh.ExportParameters(false).Q;
            const string endpoint = "https://fcm.googleapis.com/fcm/send/AbC:dEf";
            var devices = new PushDeviceStore(db);
            devices.Add(PushDevice.Subscribe(user.Id, endpoint, Base64Url.EncodeToString([0x04, .. q.X!, .. q.Y!]),
                Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), "Chrome en Windows", now));
            var alerts = new AlertStore(db);
            var alert = Alert.ForPlayer(player.Id, AlertKind.MatchCallUp, "callup:1", "Convocado", "Firma la convocatoria.", null, null, now);
            var seen = Alert.ForPlayer(player.Id, AlertKind.TrainingCall, "training:1", "Entrenamiento", "Martes.", null, null, now);
            seen.MarkSeen(now);
            alerts.Add(alert);
            alerts.Add(seen);
            await db.SaveChangesAsync();

            var queue = new PushQueue(db);
            Assert.Equal([alert.Id], (await queue.GetPendingAsync(now.AddHours(-1), 10)).Select(a => a.Id));
            Assert.Equal(1, await queue.SkipStaleAsync(now.AddHours(-1), now));
            Assert.True(await queue.ClaimAsync(alert.Id, now));
            Assert.False(await queue.ClaimAsync(alert.Id, now));
            Assert.Empty(await queue.GetPendingAsync(now.AddHours(-1), 10));

            Assert.Single(await devices.GetForRecipientAsync(null, player.Id, null));
            Assert.Empty(await devices.GetForRecipientAsync(null, other.Id, null));
            // La dirección lleva el token del navegador: distingue mayúsculas.
            Assert.NotNull(await devices.GetByEndpointAsync(endpoint));
            Assert.Null(await devices.GetByEndpointAsync(endpoint.ToUpperInvariant()));

            // Al borrar la cuenta se van sus dispositivos.
            db.Users.Remove(user);
            await db.SaveChangesAsync();
            Assert.False(await db.Set<PushDevice>().AnyAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
