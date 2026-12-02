# Crea la clave propia del trabajador de análisis para un entorno publicado (Pilot o Production). La guarda cifrada para
# este usuario de Windows en este equipo (DPAPI), donde la lee Start-Analyzer.ps1, y escribe lo que va en el .env del
# servidor: el nombre del trabajador y la huella SHA-256 de la clave. El servidor nunca guarda la clave, solo su huella;
# la clave en sí no sale nunca de este equipo ni se enseña. En Development y FakeDatos no hace falta: el trabajador usa la
# clave de pruebas de su appsettings.
#   -Environment Production  (por defecto) o Pilot.
#   -Name <nombre>           cómo se llama este trabajador (por defecto, el nombre del equipo): sale en el registro del
#                            servidor y distingue unas claves de otras si hay más de un equipo con GPU.
#   -Force                   cambia la clave que ya hubiera; la huella vieja deja de servir y hay que cambiarla en el servidor.
param(
    [ValidateSet('Pilot', 'Production')][string]$Environment = 'Production',
    [string]$Name,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'

try {
    $folder = Join-Path $env:LOCALAPPDATA 'TercerTiempo'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $keyFile = Join-Path $folder "analizador-$($Environment.ToLowerInvariant()).clave"
    if ((Test-Path -LiteralPath $keyFile) -and -not $Force) {
        throw "Ya hay una clave del trabajador para $Environment en este equipo ($keyFile). Para cambiarla, vuelve a lanzarlo con -Force y pon la huella nueva en el servidor."
    }

    # Como lo deja el servidor en el identificador del trabajador: letras, números, punto, guion y guion bajo.
    if (-not $Name) { $Name = $env:COMPUTERNAME }
    $Name = $Name -replace '[^A-Za-z0-9._-]', ''
    if ($Name.Length -gt 40) { $Name = $Name.Substring(0, 40) }
    if (-not $Name) { $Name = 'analizador' }

    $bytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $key = 'tt-' + [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hash = -join ($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($key)) | ForEach-Object { $_.ToString('x2') }) } finally { $sha.Dispose() }

    # Sin -Key, ConvertFrom-SecureString cifra con DPAPI: solo este usuario de Windows en este equipo la puede abrir.
    $protected = ConvertTo-SecureString -String $key -AsPlainText -Force | ConvertFrom-SecureString
    [System.IO.File]::WriteAllText($keyFile, $protected, (New-Object System.Text.UTF8Encoding($false)))
    Remove-Variable key, bytes

    Write-Host "Clave del trabajador «$Name» para $Environment guardada, cifrada para este usuario de Windows, en $keyFile." -ForegroundColor Green
    Write-Host ''
    Write-Host "En el .env.$($Environment.ToLowerInvariant()) del servidor (y vuelve a crear los contenedores de la API y del servicio de vídeo):" -ForegroundColor Cyan
    Write-Host '  TT_ANALYSIS_ENABLED=true'
    Write-Host "  TT_ANALYZER_NAME=$Name"
    Write-Host "  TT_ANALYZER_KEY_HASH=$hash"
    Write-Host ''
    Write-Host 'Después, en este equipo:' -ForegroundColor Cyan
    Write-Host "  .\Start-Analyzer.ps1 -Environment $Environment -Server https://<dirección de la app>"
} catch {
    Write-Host "No se pudo crear la clave del trabajador: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
