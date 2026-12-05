using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Atilen.Application.Licensing;

namespace Atilen.Infrastructure.Licensing;

// Con una pasarela de licencias que no vale, la API no arranca (LicensingOptions.Problem): una clave que falta o un
// proveedor mal escrito («Stripe») ya no se queda en la simulada sin avisar. En Production, solo Stripe en modo real.
internal sealed class LicensingOptionsValidator(IHostEnvironment environment) : IValidateOptions<LicensingOptions>
{
    public ValidateOptionsResult Validate(string? name, LicensingOptions options) =>
        options.Problem(environment.IsProduction()) is { } problem
            ? ValidateOptionsResult.Fail(problem)
            : ValidateOptionsResult.Success;
}
