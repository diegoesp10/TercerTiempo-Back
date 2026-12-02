using TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// La configuración (appsettings.{entorno}.json) se lee junto al ejecutable, se lance desde donde se lance.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });

// Una línea por mensaje con la hora: Start-Analyzer.ps1 lo guarda tal cual en su registro.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "HH:mm:ss ";
});

builder.Services.AddAnalysisWorker(builder.Configuration);

await builder.Build().RunAsync();
