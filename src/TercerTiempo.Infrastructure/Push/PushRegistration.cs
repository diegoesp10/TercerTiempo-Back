using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TercerTiempo.Application.Abstractions.Push;
using TercerTiempo.Application.Push;
using TercerTiempo.Domain.Push;
using TercerTiempo.Infrastructure.Teams;

namespace TercerTiempo.Infrastructure.Push;

internal static class PushRegistration
{
    // Notificaciones push de los avisos: suscripciones, ajustes por tipo y el envío. El proceso que las manda va aparte
    // (AddPushWorker), solo en la API.
    public static void AddPush(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PushOptions>().Bind(configuration.GetSection(PushOptions.SectionName));
        services.AddSingleton<VapidKeys>();
        services.AddSingleton<PushSignal>();
        services.AddSingleton<PushAlertInterceptor>();
        services.AddScoped<IPushDeviceStore, PushDeviceStore>();
        services.AddScoped<IPushSettingsStore, PushSettingsStore>();
        services.AddScoped<IPushQueue, PushQueue>();
        services.AddHttpClient<IPushSender, WebPushSender>(client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // Solo direcciones públicas y sin redirecciones: la dirección del servicio push la da el navegador.
                ConnectCallback = PublicAddressConnector.ConnectAsync,
                AllowAutoRedirect = false,
            });
    }

    public static void AddPushWorker(this IServiceCollection services) => services.AddHostedService<PushDispatchWorker>();
}
