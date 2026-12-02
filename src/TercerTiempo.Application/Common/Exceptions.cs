using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Common;

public sealed class NotFoundException(string code, params object[] args) : CodedException(code, args);

public sealed class ConflictException(string code, params object[] args) : CodedException(code, args);

public sealed class ForbiddenException(string code, params object[] args) : CodedException(code, args);

public sealed class UnauthenticatedException() : CodedException(ErrorCode.AuthUnauthenticated);

// Otra petición cambió la misma fila entre leerla y guardarla.
public sealed class ConcurrentChangeException() : CodedException(ErrorCode.CommonConcurrentChange);

public sealed class InvalidCredentialsException(string code = ErrorCode.AuthInvalidCredentials, params object[] args) : CodedException(code, args);

// Algo de lo que depende la petición no está disponible ahora (el envío de correo sin configurar): 503.
public sealed class ServiceUnavailableException(string code, params object[] args) : CodedException(code, args);
