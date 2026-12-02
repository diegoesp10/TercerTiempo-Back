# Genera un par de claves VAPID (P-256) para las notificaciones push de la API, en base64url: la pública (65 bytes, sin
# comprimir) y la privada (32 bytes). Nunca van al repositorio:
#   .\scripts\New-VapidKeys.ps1                Las enseña, para copiarlas a .env.production (TT_VAPID_PUBLIC_KEY y
#                                              TT_VAPID_PRIVATE_KEY).
#   .\scripts\New-VapidKeys.ps1 -UserSecrets   Las guarda en los user-secrets de la API (dotnet run en desarrollo) sin
#                                              enseñarlas.
# Start-Docker.ps1 lo usa para generarlas en los .env de desarrollo, piloto y datos falsos cuando faltan. Cambiarlas deja
# sin valor las suscripciones de los navegadores: la web vuelve a suscribir a quien tenga las notificaciones activadas la
# próxima vez que entre.
param([switch]$UserSecrets)

$ErrorActionPreference = 'Stop'

function ConvertTo-Base64Url([byte[]]$Bytes) {
    return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

# Las coordenadas y la clave privada, siempre de 32 bytes (con ceros a la izquierda si salen más cortas).
function ConvertTo-Fixed32([byte[]]$Bytes) {
    if ($Bytes.Length -eq 32) { return $Bytes }
    $fixed = New-Object byte[] 32
    [Array]::Copy($Bytes, 0, $fixed, 32 - $Bytes.Length, $Bytes.Length)
    return $fixed
}

$ecdsa = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    $parameters = $ecdsa.ExportParameters($true)
    $public = New-Object byte[] 65
    $public[0] = 0x04
    [Array]::Copy((ConvertTo-Fixed32 $parameters.Q.X), 0, $public, 1, 32)
    [Array]::Copy((ConvertTo-Fixed32 $parameters.Q.Y), 0, $public, 33, 32)
    $keys = [pscustomobject]@{
        PublicKey  = ConvertTo-Base64Url $public
        PrivateKey = ConvertTo-Base64Url (ConvertTo-Fixed32 $parameters.D)
    }
} finally {
    $ecdsa.Dispose()
}

if ($UserSecrets) {
    $project = Join-Path $PSScriptRoot '..\src\TercerTiempo.Api'
    foreach ($entry in @(@('WebPush:PublicKey', $keys.PublicKey), @('WebPush:PrivateKey', $keys.PrivateKey))) {
        dotnet user-secrets set $entry[0] $entry[1] --project $project | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "No se pudo guardar $($entry[0]) en los user-secrets de la API." }
    }
    Write-Host 'Claves VAPID guardadas en los user-secrets de la API (WebPush:PublicKey y WebPush:PrivateKey).' -ForegroundColor Green
} else {
    $keys
}
