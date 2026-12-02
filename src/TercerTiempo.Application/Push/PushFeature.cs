using System.ComponentModel;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Push;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Push;

namespace TercerTiempo.Application.Push;

public sealed record PushConfigDto(
    [property: Description("El servidor tiene claves VAPID: se pueden activar las notificaciones push.")]
    bool Available,
    [property: Description("Clave pública VAPID (base64url) para PushManager.subscribe (applicationServerKey).")]
    string? PublicKey);

public sealed record PushKindDto(
    AlertKind Kind,
    string Label,
    string Description,
    [property: Description("false si la cuenta lo ha silenciado: sigue llegando a la campanita, pero no como notificación.")]
    bool Enabled);

public sealed record PushDeviceDto(
    Guid Id,
    [property: Description("Navegador y sistema, para reconocerlo: «Chrome en Windows», «Safari en iPhone»...")]
    string Label,
    DateTimeOffset CreatedAt,
    [property: Description("Última notificación que aceptó su servicio push.")]
    DateTimeOffset? LastPushAt);

public sealed record PushSettingsDto(
    bool Available,
    string? PublicKey,
    [property: Description("Los tipos de aviso que pueden llegar a esta cuenta, cada uno con su interruptor.")]
    IReadOnlyList<PushKindDto> Kinds,
    [property: Description("Los navegadores (móvil u ordenador) que reciben las notificaciones de la cuenta.")]
    IReadOnlyList<PushDeviceDto> Devices);

public enum PushDeviceState
{
    // Recibe las notificaciones de esta cuenta.
    Mine = 1,

    // Recibía las de otra cuenta: se ha desvinculado y hay que activarlas otra vez para esta.
    Released = 2,

    // El servidor no la tiene (se quitó desde otro dispositivo o caducó).
    Unknown = 3,
}

public sealed record PushDeviceCheckDto(PushDeviceState State, Guid? DeviceId);

public sealed record PushTestDto(
    [property: Description("El servicio push del navegador la ha aceptado: debería salir en unos segundos.")]
    bool Delivered,
    [property: Description("La suscripción ya no existía y se ha quitado: hay que volver a activarlas.")]
    bool Removed);

// More: la tanda iba llena y puede quedar algo detrás.
public sealed record PushDispatchResult(int Alerts, int Delivered, int Removed, int Skipped, bool More = false);

public sealed record GetPushConfigQuery : IQuery<PushConfigDto>;

public sealed record GetPushSettingsQuery : IQuery<PushSettingsDto>;

public sealed record SubscribePushCommand(
    [property: Description("PushSubscription.endpoint: la dirección del navegador en su servicio push (https).")]
    string Endpoint,
    [property: Description("PushSubscription.toJSON().keys.p256dh (base64url).")]
    string P256dh,
    [property: Description("PushSubscription.toJSON().keys.auth (base64url).")]
    string Auth,
    [property: Description("Navegador y sistema, para la lista de dispositivos (opcional, hasta 80 caracteres).")]
    string? Label = null) : ICommand<PushSettingsDto>;

public sealed record CheckPushDeviceCommand(string Endpoint, string Auth) : ICommand<PushDeviceCheckDto>;

public sealed record UnsubscribePushCommand(string Endpoint, string Auth) : ICommand<bool>;

public sealed record RenewPushCommand(
    [property: Description("La suscripción anterior (pushsubscriptionchange: oldSubscription).")]
    string OldEndpoint,
    string OldAuth,
    string Endpoint,
    string P256dh,
    string Auth) : ICommand<bool>;

public sealed record RemovePushDeviceCommand(Guid DeviceId) : ICommand<PushSettingsDto>;

public sealed record SetPushKindCommand(AlertKind Kind, bool Enabled) : ICommand<PushSettingsDto>;

public sealed record SendTestPushCommand(
    [property: Description("La suscripción de este navegador: la prueba solo va a él.")]
    string Endpoint) : ICommand<PushTestDto>;

// Lo lanza el proceso de la API que manda las notificaciones de los avisos nuevos (no tiene ruta).
public sealed record DispatchPushesCommand : ICommand<PushDispatchResult>;

internal static class PushAccess
{
    // Entre una prueba y la siguiente al mismo dispositivo.
    public static readonly TimeSpan TestCooldown = TimeSpan.FromSeconds(10);
    // Esperas antes de repetir un envío que falló por algo pasajero.
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)];

    // Manda la notificación y repite lo pasajero. Que su servicio no conozca un dispositivo recién activado también lo es:
    // pasa con la primera suscripción de un navegador durante unos segundos.
    public static async Task<PushDelivery> SendAsync(
        IPushSender sender, PushDevice device, PushMessage message, TimeProvider clock, ILogger logger, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var outcome = await sender.SendAsync(device, message, cancellationToken);
            if (outcome == PushDelivery.Gone && device.IsNew(clock.GetUtcNow())) outcome = PushDelivery.Retry;
            if (outcome != PushDelivery.Retry || attempt >= RetryDelays.Length) return outcome;
            logger.LogInformation("Reintento de la notificación push al dispositivo {DeviceId} (intento {Attempt})", device.Id, attempt + 2);
            await Task.Delay(RetryDelays[attempt], clock, cancellationToken);
        }
    }

    // Las notificaciones son de las cuentas con perfil (club, técnico o jugador); el administrador no tiene avisos.
    public static Guid AccountOf(ICurrentUser user)
    {
        if (!user.IsAuthenticated || user.UserId is not { } userId) throw new UnauthenticatedException();
        if (user.IsAdmin || user.AccountType is null) throw new ForbiddenException(ErrorCode.AuthAdminReadOnly);
        return userId;
    }

    public static async Task<PushSettingsDto> SettingsAsync(
        Guid userId, AccountType? type, IPushDeviceStore devices, IPushSettingsStore settings, IPushSender sender, PushOptions options,
        CancellationToken cancellationToken)
    {
        var mine = await settings.GetByUserAsync(userId, cancellationToken);
        var kinds = PushKinds.For(type).Select(k => new PushKindDto(k.Kind, k.Label, k.Description, mine?.Wants(k.Kind) ?? true)).ToList();
        var list = await devices.GetByUserAsync(userId, cancellationToken);
        return new PushSettingsDto(
            sender.IsConfigured,
            sender.IsConfigured ? options.PublicKey : null,
            kinds,
            list.OrderByDescending(d => d.CreatedAt).Select(d => new PushDeviceDto(d.Id, d.Label, d.CreatedAt, d.LastPushAt)).ToList());
    }

    // Aplica al dispositivo lo que ha contestado su servicio push; true si se ha quitado.
    public static bool Apply(PushDevice device, PushDelivery outcome, IPushDeviceStore devices, DateTimeOffset now)
    {
        switch (outcome)
        {
            case PushDelivery.Delivered:
                device.Delivered(now);
                return false;
            case PushDelivery.Gone:
                devices.Remove(device);
                return true;
            case PushDelivery.Rejected when device.Rejected():
                devices.Remove(device);
                return true;
            default:
                return false;
        }
    }
}

internal sealed class SubscribePushValidator : AbstractValidator<SubscribePushCommand>
{
    public SubscribePushValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
        RuleFor(x => x.P256dh).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Auth).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Label).MaximumLength(200);
    }
}

internal sealed class CheckPushDeviceValidator : AbstractValidator<CheckPushDeviceCommand>
{
    public CheckPushDeviceValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
        RuleFor(x => x.Auth).NotEmpty().MaximumLength(200);
    }
}

internal sealed class UnsubscribePushValidator : AbstractValidator<UnsubscribePushCommand>
{
    public UnsubscribePushValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
        RuleFor(x => x.Auth).NotEmpty().MaximumLength(200);
    }
}

internal sealed class RenewPushValidator : AbstractValidator<RenewPushCommand>
{
    public RenewPushValidator()
    {
        RuleFor(x => x.OldEndpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
        RuleFor(x => x.OldAuth).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
        RuleFor(x => x.P256dh).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Auth).NotEmpty().MaximumLength(200);
    }
}

internal sealed class SetPushKindValidator : AbstractValidator<SetPushKindCommand>
{
    public SetPushKindValidator()
    {
        RuleFor(x => x.Kind).IsInEnum().WithCatalogMessage(ErrorCode.PushKindInvalid);
    }
}

internal sealed class SendTestPushValidator : AbstractValidator<SendTestPushCommand>
{
    public SendTestPushValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(PushDevice.MaxEndpointLength);
    }
}

internal sealed class GetPushConfigHandler(IPushSender sender, IOptions<PushOptions> options) : IQueryHandler<GetPushConfigQuery, PushConfigDto>
{
    public Task<PushConfigDto> Handle(GetPushConfigQuery query, CancellationToken cancellationToken) =>
        Task.FromResult(new PushConfigDto(sender.IsConfigured, sender.IsConfigured ? options.Value.PublicKey : null));
}

internal sealed class GetPushSettingsHandler(
    ICurrentUser currentUser, IPushDeviceStore devices, IPushSettingsStore settings, IPushSender sender, IOptions<PushOptions> options)
    : IQueryHandler<GetPushSettingsQuery, PushSettingsDto>
{
    public Task<PushSettingsDto> Handle(GetPushSettingsQuery query, CancellationToken cancellationToken) =>
        PushAccess.SettingsAsync(PushAccess.AccountOf(currentUser), currentUser.AccountType, devices, settings, sender, options.Value, cancellationToken);
}

internal sealed class SubscribePushHandler(
    ICurrentUser currentUser, IPushDeviceStore devices, IPushSettingsStore settings, IPushSender sender, IOptions<PushOptions> options,
    IUnitOfWork unitOfWork, TimeProvider clock) : ICommandHandler<SubscribePushCommand, PushSettingsDto>
{
    public async Task<PushSettingsDto> Handle(SubscribePushCommand command, CancellationToken cancellationToken)
    {
        var userId = PushAccess.AccountOf(currentUser);
        if (!sender.IsConfigured) throw new DomainException(ErrorCode.PushNotConfigured);
        var endpoint = PushDevice.ValidEndpoint(command.Endpoint);
        if (!options.Value.IsAllowedHost(endpoint)) throw new DomainException(ErrorCode.PushServiceNotAllowed);

        var now = clock.GetUtcNow();
        var device = await devices.GetByEndpointAsync(endpoint, cancellationToken);
        if (device is null)
        {
            devices.Add(PushDevice.Subscribe(userId, endpoint, command.P256dh, command.Auth, command.Label, now));
        }
        else
        {
            // Las claves van con la suscripción: quien no tiene su secreto no es ese navegador y no puede quedársela.
            if (!device.HasSecret(command.Auth)) throw new DomainException(ErrorCode.PushSubscriptionInvalid);
            device.Relink(userId, command.P256dh, command.Auth, command.Label, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await PushAccess.SettingsAsync(userId, currentUser.AccountType, devices, settings, sender, options.Value, cancellationToken);
    }
}

// Al entrar con una cuenta en un navegador que ya tenía las notificaciones activadas: si eran de otra cuenta, dejan de
// llegarle (quien tiene ahora el navegador es otra persona) y esta tiene que activarlas si las quiere.
internal sealed class CheckPushDeviceHandler(ICurrentUser currentUser, IPushDeviceStore devices, IUnitOfWork unitOfWork)
    : ICommandHandler<CheckPushDeviceCommand, PushDeviceCheckDto>
{
    public async Task<PushDeviceCheckDto> Handle(CheckPushDeviceCommand command, CancellationToken cancellationToken)
    {
        var userId = PushAccess.AccountOf(currentUser);
        var device = await devices.GetByEndpointAsync(command.Endpoint.Trim(), cancellationToken);
        if (device is null || !device.HasSecret(command.Auth)) return new PushDeviceCheckDto(PushDeviceState.Unknown, null);
        if (device.UserId == userId) return new PushDeviceCheckDto(PushDeviceState.Mine, device.Id);

        devices.Remove(device);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PushDeviceCheckDto(PushDeviceState.Released, null);
    }
}

// Sin sesión: al salir de la cuenta (el token puede haber caducado ya) o desde el propio navegador. Basta con tener la
// suscripción y su secreto.
internal sealed class UnsubscribePushHandler(IPushDeviceStore devices, IUnitOfWork unitOfWork) : ICommandHandler<UnsubscribePushCommand, bool>
{
    public async Task<bool> Handle(UnsubscribePushCommand command, CancellationToken cancellationToken)
    {
        var device = await devices.GetByEndpointAsync(command.Endpoint.Trim(), cancellationToken);
        if (device is null || !device.HasSecret(command.Auth)) return false;

        devices.Remove(device);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// Sin sesión: el navegador cambia la suscripción por su cuenta y su service worker avisa con la anterior y la nueva.
internal sealed class RenewPushHandler(IPushDeviceStore devices, IOptions<PushOptions> options, IUnitOfWork unitOfWork)
    : ICommandHandler<RenewPushCommand, bool>
{
    public async Task<bool> Handle(RenewPushCommand command, CancellationToken cancellationToken)
    {
        var device = await devices.GetByEndpointAsync(command.OldEndpoint.Trim(), cancellationToken);
        if (device is null || !device.HasSecret(command.OldAuth)) return false;

        var endpoint = PushDevice.ValidEndpoint(command.Endpoint);
        if (!options.Value.IsAllowedHost(endpoint)) throw new DomainException(ErrorCode.PushServiceNotAllowed);
        if (endpoint != device.Endpoint && await devices.GetByEndpointAsync(endpoint, cancellationToken) is not null)
        {
            // La nueva ya está registrada: sobra la anterior.
            devices.Remove(device);
        }
        else
        {
            device.Renew(endpoint, command.P256dh, command.Auth);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

internal sealed class RemovePushDeviceHandler(
    ICurrentUser currentUser, IPushDeviceStore devices, IPushSettingsStore settings, IPushSender sender, IOptions<PushOptions> options,
    IUnitOfWork unitOfWork) : ICommandHandler<RemovePushDeviceCommand, PushSettingsDto>
{
    public async Task<PushSettingsDto> Handle(RemovePushDeviceCommand command, CancellationToken cancellationToken)
    {
        var userId = PushAccess.AccountOf(currentUser);
        var device = await devices.GetByIdAsync(command.DeviceId, cancellationToken);
        if (device is null || device.UserId != userId) throw new NotFoundException(ErrorCode.PushDeviceNotFound);

        devices.Remove(device);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await PushAccess.SettingsAsync(userId, currentUser.AccountType, devices, settings, sender, options.Value, cancellationToken);
    }
}

internal sealed class SetPushKindHandler(
    ICurrentUser currentUser, IPushDeviceStore devices, IPushSettingsStore settings, IPushSender sender, IOptions<PushOptions> options,
    IUnitOfWork unitOfWork) : ICommandHandler<SetPushKindCommand, PushSettingsDto>
{
    public async Task<PushSettingsDto> Handle(SetPushKindCommand command, CancellationToken cancellationToken)
    {
        var userId = PushAccess.AccountOf(currentUser);
        if (PushKinds.For(currentUser.AccountType).All(k => k.Kind != command.Kind)) throw new DomainException(ErrorCode.PushKindInvalid);

        var mine = await settings.GetByUserAsync(userId, cancellationToken);
        if (mine is null)
        {
            mine = PushSettings.For(userId);
            settings.Add(mine);
        }

        mine.Set(command.Kind, command.Enabled);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await PushAccess.SettingsAsync(userId, currentUser.AccountType, devices, settings, sender, options.Value, cancellationToken);
    }
}

internal sealed class SendTestPushHandler(
    ICurrentUser currentUser, IPushDeviceStore devices, IPushSender sender, IUnitOfWork unitOfWork, TimeProvider clock,
    ILogger<SendTestPushHandler> logger)
    : ICommandHandler<SendTestPushCommand, PushTestDto>
{
    public async Task<PushTestDto> Handle(SendTestPushCommand command, CancellationToken cancellationToken)
    {
        var userId = PushAccess.AccountOf(currentUser);
        if (!sender.IsConfigured) throw new DomainException(ErrorCode.PushNotConfigured);
        var device = await devices.GetByEndpointAsync(command.Endpoint.Trim(), cancellationToken);
        if (device is null || device.UserId != userId) throw new DomainException(ErrorCode.PushNoDevice);

        var now = clock.GetUtcNow();
        if (device.LastPushAt is { } last && now - last < PushAccess.TestCooldown) throw new DomainException(ErrorCode.PushTestTooSoon);

        var outcome = await PushAccess.SendAsync(sender, device, PushContent.Test(), clock, logger, cancellationToken);
        var removed = PushAccess.Apply(device, outcome, devices, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PushTestDto(outcome == PushDelivery.Delivered, removed);
    }
}
