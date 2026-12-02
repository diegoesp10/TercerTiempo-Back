# Arranca el trabajador de análisis (TercerTiempo.AnalysisWorker) en este equipo, con su GPU y TercerTiempo.Analisis: pide
# trabajo a la app por HTTPS con su propia clave (/media/analyzer), baja cada vídeo (o lo lee del volumen de Docker si la
# app corre en este mismo equipo), lanza el analizador y devuelve la propuesta. Nunca toca la base ni el disco del
# servidor. Mientras corre late cada medio minuto: si no hay ningún trabajador conectado, el acta interna lo avisa.
#   -Environment FakeDatos   (por defecto), Development, Pilot o Production: el entorno de la app.
#   -Server <dirección>      la de la app (https://...). Sin ella, TT_PUBLIC_URL del .env del entorno en este equipo; si
#                            tampoco está, en Development y FakeDatos la de Docker en este equipo (http://127.0.0.1:8180)
#                            y en Pilot y Production hay que darla.
#   -Download                baja siempre el vídeo por HTTPS aunque la app corra en este equipo (el camino de un equipo
#                            aparte, para probarlo).
#   -VideosDirectory         la carpeta de los vídeos de la app si no es la del volumen de Docker (solo con la app en
#                            este equipo).
#   -Segment 20:00-25:00     analiza solo ese tramo de cada vídeo (para probar sin esperar el partido entero).
#   -Background              lo lanza Start-Docker.ps1 en una ventana minimizada: si algo falla, la ventana espera a que
#                            se lea el mensaje.
#   -Database, -Port         ya no hacen nada (el trabajador no toca la base ni abre puertos); se aceptan para no romper
#                            a quien los pase.
# La clave: en Development y FakeDatos, la de pruebas de su appsettings (su huella está en el servicio de vídeo); en Pilot
# y Production, la que crea New-AnalyzerKey.ps1, guardada cifrada para este usuario de Windows (DPAPI).
# Antes de arrancar comprueba lo que hace falta y dice qué falta: uv, los pesos de modelos/, «uv sync --frozen» del
# analizador y que torch vea CUDA. Solo uno por entorno a la vez. Los vídeos bajados y lo que deja el analizador se quedan en
# %LOCALAPPDATA%\TercerTiempo\analizador\<entorno> hasta que el club borra el vídeo en la app. La salida queda también en
# %LOCALAPPDATA%\TercerTiempo\analizador-<entorno>.log. Se para con Ctrl+C (lo que tuviera a medias vuelve a la cola).
param(
    [ValidateSet('Development', 'FakeDatos', 'Pilot', 'Production')][string]$Environment = 'FakeDatos',
    [string]$Server,
    [switch]$Download,
    [string]$VideosDirectory,
    [string]$Segment,
    [switch]$Background,
    [ValidateSet('Local', 'Container')][string]$Database,
    [int]$Port
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$Host.UI.RawUI.WindowTitle = "Analizador de vídeo ($Environment)"

$logFolder = Join-Path $env:LOCALAPPDATA 'TercerTiempo'
New-Item -ItemType Directory -Force -Path $logFolder | Out-Null
$logFile = Join-Path $logFolder "analizador-$($Environment.ToLowerInvariant()).log"
try { Start-Transcript -LiteralPath $logFile -Force | Out-Null } catch { }

function Read-EnvFile([string]$Path) {
    $values = @{}
    foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$') {
            $name = $Matches[1]
            $value = $Matches[2].Trim()
            # Como Docker Compose: un valor entre comillas, sin ellas.
            if ($value -match '^"(.*)"$' -or $value -match "^'(.*)'$") { $value = $Matches[1] }
            $values[$name] = $value
        }
    }
    return $values
}

# Ejecuta un comando nativo sin que Windows PowerShell 5.1 convierta sus avisos de stderr en errores; devuelve el código.
function Invoke-Quiet([scriptblock]$Command) {
    $ErrorActionPreference = 'Continue'
    & $Command 2>&1 | ForEach-Object { "$_" } | Out-Host
    return $LASTEXITCODE
}

function Find-Uv {
    $command = Get-Command uv -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($candidate in @(
            (Join-Path $env:APPDATA 'Python\Python314\Scripts\uv.exe'),
            (Join-Path $env:APPDATA 'Python\Python313\Scripts\uv.exe'),
            (Join-Path $env:USERPROFILE '.local\bin\uv.exe'))) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}

# La carpeta de los vídeos de la app en este equipo, si se puede leer y escribir (el analizador deja su salida en analysis\).
function Test-SharedVideos([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return "no se encuentra $Path" }
    $outputFolder = Join-Path $Path 'analysis'
    try {
        New-Item -ItemType Directory -Force -Path $outputFolder | Out-Null
        $probe = Join-Path $outputFolder ".escritura-$PID"
        Set-Content -LiteralPath $probe -Value 'ok' -Encoding ascii
        Remove-Item -LiteralPath $probe -Force
        return $null
    } catch {
        return "no se puede escribir en $outputFolder ($($_.Exception.Message))"
    }
}

$mutex = $null
try {
    # Solo un trabajador por entorno: Start-Docker.ps1 mira este mismo nombre antes de lanzar otro.
    $created = $false
    $mutex = New-Object System.Threading.Mutex($true, "Local\TercerTiempo.Analizador.$Environment", [ref]$created)
    if (-not $created) {
        $mutex.Dispose()
        $mutex = $null
        Write-Host "Ya hay un analizador de vídeo de $Environment en marcha en este equipo: no se arranca otro." -ForegroundColor Yellow
        return
    }
    if ($Database -or $Port) { Write-Host 'El trabajador de análisis ya no usa -Database ni -Port: habla con la app por HTTPS.' -ForegroundColor DarkGray }

    $local = $Environment -in 'Development', 'FakeDatos'
    $envFile = Join-Path $PSScriptRoot ".env.$($Environment.ToLowerInvariant())"
    $settings = if (Test-Path -LiteralPath $envFile) { Read-EnvFile $envFile } else { @{} }

    # La dirección de la app; en local, si el .env no la dice, la de appsettings.<entorno>.json (http://127.0.0.1:8180).
    if (-not $Server) { $Server = $settings['TT_PUBLIC_URL'] }
    if (-not $Server -and -not $local) {
        throw "Indica la dirección de la app con -Server https://... (o ponla en TT_PUBLIC_URL de $envFile)."
    }
    if ($Server) { $env:AnalysisWorker__Server = $Server.Trim().TrimEnd('/') } else { Remove-Item Env:AnalysisWorker__Server -ErrorAction SilentlyContinue }

    # La clave: en local, la de pruebas de appsettings.<entorno>.json; publicada, la de New-AnalyzerKey.ps1 (DPAPI).
    if ($local) {
        Remove-Item Env:AnalysisWorker__Key -ErrorAction SilentlyContinue
    } else {
        $keyFile = Join-Path $logFolder "analizador-$($Environment.ToLowerInvariant()).clave"
        if (-not (Test-Path -LiteralPath $keyFile)) {
            throw "Falta la clave de este trabajador para ${Environment}: créala con .\New-AnalyzerKey.ps1 -Environment $Environment y pon su huella en el servidor."
        }
        try {
            $secure = (Get-Content -LiteralPath $keyFile -Raw).Trim() | ConvertTo-SecureString
            $env:AnalysisWorker__Key = (New-Object System.Net.NetworkCredential('', $secure)).Password
        } catch {
            throw "No se puede abrir la clave guardada en $keyFile (solo la abre el usuario de Windows que la creó, en este equipo): vuelve a crearla con .\New-AnalyzerKey.ps1 -Environment $Environment -Force."
        }
    }

    # Con la app en este mismo equipo, el vídeo se lee de su carpeta sin bajarlo (salvo con -Download).
    $shared = $null
    if (-not $Download) {
        if ($VideosDirectory) {
            $problem = Test-SharedVideos $VideosDirectory
            if ($problem) { throw "La carpeta de vídeos indicada no vale: $problem." }
            $shared = $VideosDirectory
        } elseif ($Environment -ne 'Production' -and $settings['TT_DATA_VOLUME']) {
            # Docker Desktop expone sus volúmenes a Windows por aquí (una sola distribución docker-desktop desde la 4.30).
            $volume = "\\wsl.localhost\docker-desktop\mnt\docker-desktop-disk\data\docker\volumes\$($settings['TT_DATA_VOLUME'])\_data\videos"
            $problem = Test-SharedVideos $volume
            if ($problem) { Write-Warning "Los vídeos de $Environment no se pueden leer de Docker ($problem): se bajan por la API." }
            else { $shared = $volume }
        }
    }

    $analyzer = Join-Path $PSScriptRoot 'src\TercerTiempo.Analisis'
    $uv = Find-Uv
    if (-not $uv) { throw 'No se encuentra uv: instálalo con «python -m pip install --user uv» (o «winget install astral-sh.uv») y vuelve a lanzar el script.' }
    Write-Host "uv: $uv" -ForegroundColor DarkGray

    # Los tres detectores son RF-DETR entrenados aquí, con sus pesos de PyTorch. Antes que el entorno: sin ellos (una copia
    # del repositorio, que no los lleva) no tiene sentido bajar varios GB de Python.
    foreach ($detector in @(@{ Que = 'balon'; Nombre = 'del balón' }, @{ Que = 'jugadores'; Nombre = 'de jugadores' }, @{ Que = 'campo'; Nombre = 'del campo' })) {
        $weights = Join-Path $analyzer "modelos\rfdetr\$($detector.Que).pth"
        if (-not (Test-Path -LiteralPath $weights)) {
            throw "Falta el detector $($detector.Nombre) en $analyzer\modelos\rfdetr ($($detector.Que).pth). Entrénalo con «tt-analisis entrenar-$($detector.Que)»."
        }
    }

    # El entorno de Python, exactamente como dice uv.lock (--frozen: nada de resolver versiones nuevas; --inexact: no
    # quita lo instalado aparte, como pytest).
    Write-Host 'Preparando el entorno de Python del analizador (uv sync --frozen)...' -ForegroundColor Cyan
    Push-Location -LiteralPath $analyzer
    try {
        if ((Invoke-Quiet { & $uv sync --frozen --inexact }) -ne 0) { throw "«uv sync --frozen» falló en ${analyzer}: revisa la salida de arriba (¿sin conexión la primera vez?)." }

        Write-Host 'Comprobando que torch ve la GPU (CUDA)...' -ForegroundColor Cyan
        # Sin comillas dobles dentro: Windows PowerShell 5.1 las quita al pasar el argumento a un programa nativo.
        $probeCode = 'import sys, torch; ok = torch.cuda.is_available(); print((''GPU: '' + torch.cuda.get_device_name(0)) if ok else (''torch '' + torch.__version__ + '' sin CUDA'')); sys.exit(0 if ok else 3)'
        if ((Invoke-Quiet { & $uv run --frozen python -c $probeCode }) -ne 0) {
            throw 'torch no ve ninguna GPU con CUDA: actualiza el controlador de NVIDIA (nvidia-smi debe funcionar) y comprueba que uv.lock trae torch con CUDA (índice pytorch-cu128).'
        }
    } finally {
        Pop-Location
    }

    $env:DOTNET_ENVIRONMENT = $Environment
    $env:AnalysisWorker__Directory = $analyzer
    $env:AnalysisWorker__UvPath = $uv
    # En Windows PowerShell, dejar vacía una variable de entorno la quita: sin carpeta compartida, siempre por HTTPS.
    $env:AnalysisWorker__SharedVideosDirectory = if ($shared) { $shared } else { '' }
    if ($Segment) { $env:AnalysisWorker__Segment = $Segment } else { Remove-Item Env:AnalysisWorker__Segment -ErrorAction SilentlyContinue }

    $where = if ($Server) { $Server } else { 'la app de este equipo' }
    $how = if ($shared) { "lee los vídeos de $shared" } else { 'baja los vídeos por la API' }
    Write-Host "Trabajador de análisis ($Environment) contra ${where}: $how$(if ($Segment) { ", solo el tramo $Segment" })" -ForegroundColor Cyan
    Write-Host "Atiende la cola de análisis de la app; Ctrl+C para parar. Registro: $logFile" -ForegroundColor Cyan
    $ErrorActionPreference = 'Continue'
    dotnet run --project src\TercerTiempo.AnalysisWorker --no-launch-profile
    # Un fallo al arrancar (sin clave, sin compilar) deja el código distinto de 0; Ctrl+C para el script antes de llegar.
    if ($LASTEXITCODE) { throw "El trabajador de análisis terminó con el código $LASTEXITCODE (detalles arriba y en $logFile)." }
} catch {
    Write-Host "No se pudo arrancar el analizador de vídeo: $($_.Exception.Message)" -ForegroundColor Red
    if ($Background) { Read-Host 'Pulsa Intro para cerrar esta ventana' | Out-Null }
    exit 1
} finally {
    Remove-Item Env:AnalysisWorker__Key -ErrorAction SilentlyContinue
    if ($mutex) { $mutex.ReleaseMutex(); $mutex.Dispose() }
    try { Stop-Transcript | Out-Null } catch { }
}
