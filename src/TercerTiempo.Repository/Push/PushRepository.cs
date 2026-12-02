using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Push;
using TercerTiempo.Domain.Alerts;

namespace TercerTiempo.Repository.Push;

public interface IPushRepository
{
    Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default);
    Task<PushSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<PushSettingsDto> SubscribeAsync(string endpoint, string p256dh, string auth, string? label, CancellationToken cancellationToken = default);
    Task<PushDeviceCheckDto> CheckAsync(string endpoint, string auth, CancellationToken cancellationToken = default);
    Task<bool> UnsubscribeAsync(string endpoint, string auth, CancellationToken cancellationToken = default);
    Task<bool> RenewAsync(string oldEndpoint, string oldAuth, string endpoint, string p256dh, string auth, CancellationToken cancellationToken = default);
    Task<PushSettingsDto> RemoveDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default);
    Task<PushSettingsDto> SetKindAsync(AlertKind kind, bool enabled, CancellationToken cancellationToken = default);
    Task<PushTestDto> SendTestAsync(string endpoint, CancellationToken cancellationToken = default);
}

internal sealed class PushRepository(
    IQueryHandler<GetPushConfigQuery, PushConfigDto> getConfig,
    IQueryHandler<GetPushSettingsQuery, PushSettingsDto> getSettings,
    ICommandHandler<SubscribePushCommand, PushSettingsDto> subscribe,
    ICommandHandler<CheckPushDeviceCommand, PushDeviceCheckDto> check,
    ICommandHandler<UnsubscribePushCommand, bool> unsubscribe,
    ICommandHandler<RenewPushCommand, bool> renew,
    ICommandHandler<RemovePushDeviceCommand, PushSettingsDto> removeDevice,
    ICommandHandler<SetPushKindCommand, PushSettingsDto> setKind,
    ICommandHandler<SendTestPushCommand, PushTestDto> sendTest) : IPushRepository
{
    public Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default) =>
        getConfig.Handle(new GetPushConfigQuery(), cancellationToken);

    public Task<PushSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        getSettings.Handle(new GetPushSettingsQuery(), cancellationToken);

    public Task<PushSettingsDto> SubscribeAsync(string endpoint, string p256dh, string auth, string? label, CancellationToken cancellationToken = default) =>
        subscribe.Handle(new SubscribePushCommand(endpoint, p256dh, auth, label), cancellationToken);

    public Task<PushDeviceCheckDto> CheckAsync(string endpoint, string auth, CancellationToken cancellationToken = default) =>
        check.Handle(new CheckPushDeviceCommand(endpoint, auth), cancellationToken);

    public Task<bool> UnsubscribeAsync(string endpoint, string auth, CancellationToken cancellationToken = default) =>
        unsubscribe.Handle(new UnsubscribePushCommand(endpoint, auth), cancellationToken);

    public Task<bool> RenewAsync(string oldEndpoint, string oldAuth, string endpoint, string p256dh, string auth, CancellationToken cancellationToken = default) =>
        renew.Handle(new RenewPushCommand(oldEndpoint, oldAuth, endpoint, p256dh, auth), cancellationToken);

    public Task<PushSettingsDto> RemoveDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default) =>
        removeDevice.Handle(new RemovePushDeviceCommand(deviceId), cancellationToken);

    public Task<PushSettingsDto> SetKindAsync(AlertKind kind, bool enabled, CancellationToken cancellationToken = default) =>
        setKind.Handle(new SetPushKindCommand(kind, enabled), cancellationToken);

    public Task<PushTestDto> SendTestAsync(string endpoint, CancellationToken cancellationToken = default) =>
        sendTest.Handle(new SendTestPushCommand(endpoint), cancellationToken);
}
