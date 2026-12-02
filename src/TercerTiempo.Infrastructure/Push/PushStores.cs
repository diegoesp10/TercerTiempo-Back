using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Push;
using TercerTiempo.Infrastructure.Identity;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Persistence.Configurations;

namespace TercerTiempo.Infrastructure.Push;

internal sealed class PushDeviceStore(AppDbContext db) : IPushDeviceStore
{
    public Task<PushDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Set<PushDevice>().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<PushDevice?> GetByEndpointAsync(string endpoint, CancellationToken cancellationToken = default) =>
        db.Set<PushDevice>().FirstOrDefaultAsync(d => d.Endpoint == endpoint, cancellationToken);

    public async Task<IReadOnlyList<PushDevice>> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await db.Set<PushDevice>().Where(d => d.UserId == userId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PushDevice>> GetForRecipientAsync(Guid? clubId, Guid? playerId, Guid? coachId, CancellationToken cancellationToken = default)
    {
        // La cuenta de cada perfil: el club, el jugador o el técnico guardan la suya.
        IQueryable<Guid>? owner =
            clubId is { } club ? db.Clubs.Where(c => c.Id == club).Select(c => c.UserId)
            : playerId is { } player ? db.Players.Where(p => p.Id == player).Select(p => p.UserId)
            : coachId is { } coach ? db.Coaches.Where(c => c.Id == coach).Select(c => c.UserId)
            : null;
        if (owner is null) return [];
        return await db.Set<PushDevice>().Where(d => owner.Contains(d.UserId)).ToListAsync(cancellationToken);
    }

    public void Add(PushDevice device) => db.Set<PushDevice>().Add(device);

    public void Remove(PushDevice device) => db.Set<PushDevice>().Remove(device);
}

internal sealed class PushSettingsStore(AppDbContext db) : IPushSettingsStore
{
    public Task<PushSettings?> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.Set<PushSettings>().FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

    public void Add(PushSettings settings) => db.Set<PushSettings>().Add(settings);
}

internal sealed class PushQueue(AppDbContext db) : IPushQueue
{
    public async Task<IReadOnlyList<Alert>> GetPendingAsync(DateTimeOffset since, int take, CancellationToken cancellationToken = default) =>
        await db.Set<Alert>().AsNoTracking()
            .Where(a => a.PushedAt == null && a.SeenAt == null && a.ResolvedAt == null && a.CreatedAt >= since)
            .OrderBy(a => a.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<bool> ClaimAsync(Guid alertId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        await db.Set<Alert>().Where(a => a.Id == alertId && a.PushedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.PushedAt, now), cancellationToken) == 1;

    public Task<int> SkipStaleAsync(DateTimeOffset before, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        db.Set<Alert>().Where(a => a.PushedAt == null && (a.CreatedAt < before || a.SeenAt != null || a.ResolvedAt != null))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.PushedAt, now), cancellationToken);
}

internal sealed class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> builder)
    {
        builder.ToTable("PushDevices");
        builder.ConfigureAggregate();

        // La dirección distingue mayúsculas (lleva el token del navegador): intercalación binaria, también en el índice único.
        builder.Property(d => d.Endpoint).HasMaxLength(PushDevice.MaxEndpointLength).IsUnicode(false).UseCollation("Latin1_General_BIN2").IsRequired();
        builder.Property(d => d.P256dh).HasMaxLength(200).IsUnicode(false).IsRequired();
        builder.Property(d => d.Auth).HasMaxLength(200).IsUnicode(false).IsRequired();
        builder.Property(d => d.Label).HasMaxLength(PushDevice.MaxLabelLength).IsRequired();

        builder.HasIndex(d => d.Endpoint).IsUnique();
        builder.HasIndex(d => d.UserId);
        // Al borrar la cuenta se van sus dispositivos.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PushSettingsConfiguration : IEntityTypeConfiguration<PushSettings>
{
    public void Configure(EntityTypeBuilder<PushSettings> builder)
    {
        builder.ToTable("PushSettings");
        builder.ConfigureAggregate();
        builder.Ignore(s => s.Muted);

        builder.Property(s => s.MutedKinds).HasMaxLength(PushSettings.MaxMutedLength).IsUnicode(false).IsRequired();

        builder.HasIndex(s => s.UserId).IsUnique();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
