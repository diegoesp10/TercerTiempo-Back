# Pasa a Atilen lo que vive fuera de los repositorios. Se lanza una sola vez en este equipo, después de fusionar la rama
# cambio-de-nombre-atilen en develop (backend y frontal) y de traerla a la carpeta del proyecto. Antes, cerrar el
# trabajador de análisis y el visor del Ojeador si están abiertos.
#
# No borra nada: renombra las bases de datos y el login de SQL Server (se pueden volver a renombrar), copia los volúmenes
# de Docker y los secretos de la API, y mueve las carpetas locales. Al acabar dice qué queda con el nombre viejo, para
# quitarlo a mano cuando todo funcione.
#
#   .\scripts\Rename-ToAtilen.ps1             todo
#   .\scripts\Rename-ToAtilen.ps1 -WhatIf     dice lo que haría, sin hacer nada
#   -SqlServer <servidor>                     SQL Server de Windows, con la cuenta de Windows (por defecto localhost)
#   -SkipDatabases, -SkipDocker, -SkipFiles   se salta esa parte (p. ej. para repetir solo Docker cuando arranque)
#
# Lo que hace:
#   Docker     para y quita los contenedores tercer-tiempo-* (los datos están en los volúmenes) y copia cada volumen
#              tercer-tiempo-* en su atilen-*. Start-Docker.ps1 crea después la red atilen-net y los contenedores nuevos.
#   SQL Server TercerTiempo -> Atilen, tercertiempo_DatosFake -> atilen_DatosFake, tercertiempo_DatosReales ->
#              atilen_DatosReales y tercertiempo_Piloto -> atilen_Piloto; el login tercertiempo_app -> atilen_app y
#              su usuario en cada base. Los ficheros .mdf/.ldf conservan su nombre (no hace falta cambiarlo).
#   Ficheros   %LOCALAPPDATA%\TercerTiempo -> %LOCALAPPDATA%\Atilen (clave y carpeta del trabajador de análisis,
#              revisiones y perfil del visor); los secretos de la API (user-secrets tercer-tiempo-api -> atilen-api);
#              los nombres de los .env sin versionar; lo que no va en git y se quedó en src\TercerTiempo.* (escudos y
#              fotos de src\TercerTiempo.Api\data, pesos y salidas del analizador...) a su carpeta nueva; y las rutas
#              de .claude\launch.json de la carpeta del proyecto.
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$SqlServer = 'localhost',
    [switch]$SkipDatabases,
    [switch]$SkipDocker,
    [switch]$SkipFiles
)
$ErrorActionPreference = 'Stop'
$backend = Split-Path -Parent $PSScriptRoot
$project = Split-Path -Parent $backend
$frontend = Join-Path $project 'frontend'
$leftovers = New-Object System.Collections.Generic.List[string]

# Ejecuta un comando nativo y falla con su código de salida (sus avisos van a stderr, que Windows PowerShell 5.1
# convierte en errores con 'Stop').
function Invoke-Native([scriptblock]$Command, [string]$Message) {
    $ErrorActionPreference = 'Continue'
    $output = & $Command 2>&1
    if ($LASTEXITCODE -ne 0) { throw "$Message $output" }
    return $output
}

function Write-Step([string]$Text) { Write-Host $Text -ForegroundColor Cyan }

# Mueve una carpeta entera o, si la nueva ya existe, lo que en ella falte. Nunca pisa nada.
function Move-FolderContents([string]$From, [string]$To, [string[]]$Skip = @()) {
    if (-not (Test-Path -LiteralPath $From)) { return }
    if (-not (Test-Path -LiteralPath $To) -and $Skip.Count -eq 0) {
        if ($PSCmdlet.ShouldProcess($From, "mover a $To")) { Move-Item -LiteralPath $From -Destination $To }
        return
    }
    if (-not (Test-Path -LiteralPath $To)) {
        if ($PSCmdlet.ShouldProcess($To, 'crear la carpeta')) { New-Item -ItemType Directory -Path $To | Out-Null }
    }
    foreach ($item in Get-ChildItem -LiteralPath $From -Force) {
        if ($Skip -contains $item.Name -or ($Skip | Where-Object { $item.Name -like $_ })) { continue }
        $target = Join-Path $To $item.Name
        if (Test-Path -LiteralPath $target) {
            Write-Warning "Ya existe ${target}: dejo $($item.FullName) donde está."
            continue
        }
        if ($PSCmdlet.ShouldProcess($item.FullName, "mover a $To")) { Move-Item -LiteralPath $item.FullName -Destination $target }
    }
    if (-not (Get-ChildItem -LiteralPath $From -Force)) {
        if ($PSCmdlet.ShouldProcess($From, 'quitar la carpeta vacía')) { Remove-Item -LiteralPath $From }
    } else {
        $leftovers.Add("$From (lo que queda se puede borrar: $((Get-ChildItem -LiteralPath $From -Force | ForEach-Object Name) -join ', '))")
    }
}

# Cambia los nombres viejos en un fichero de texto conservando su codificación (con o sin BOM).
function Update-Names([string]$Path, [hashtable]$Replacements) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [IO.File]::ReadAllText($Path)
    $new = $text
    foreach ($old in $Replacements.Keys) { $new = $new.Replace($old, $Replacements[$old]) }
    if ($new -eq $text) { return }
    if ($PSCmdlet.ShouldProcess($Path, 'cambiar los nombres viejos')) {
        [IO.File]::WriteAllText($Path, $new, (New-Object Text.UTF8Encoding $hasBom))
        Write-Host "  $Path" -ForegroundColor Green
    }
}

# --- Docker ---------------------------------------------------------------------------------------------------------
if (-not $SkipDocker) {
    Write-Step 'Docker: contenedores y volúmenes'
    $ErrorActionPreference = 'Continue'
    docker info --format '{{.OSType}}' 2>$null | Out-Null
    $dockerUp = $LASTEXITCODE -eq 0
    $ErrorActionPreference = 'Stop'
    if (-not $dockerUp) {
        Write-Warning 'Docker Desktop no está en marcha: me salto los contenedores y los volúmenes. Cuando arranque: .\scripts\Rename-ToAtilen.ps1 -SkipDatabases -SkipFiles'
    } else {
        foreach ($container in (docker ps -a --format '{{.Names}}' | Where-Object { $_ -like 'tercer-tiempo-*' })) {
            if ($PSCmdlet.ShouldProcess($container, 'parar y quitar el contenedor (sus datos siguen en los volúmenes)')) {
                Invoke-Native { docker rm -f $container } "No se pudo quitar $container." | Out-Null
                Write-Host "  quitado $container" -ForegroundColor Green
            }
        }
        $volumes = @(docker volume ls --format '{{.Name}}' | Where-Object { $_ -like 'tercer-tiempo-*' })
        if ($volumes.Count -gt 0) {
            # Para copiar hace falta una imagen con sh: la de la API, vieja o nueva (las dos se construyen en local).
            $images = @(docker images --format '{{.Repository}}:{{.Tag}}')
            $image = @('tercer-tiempo-api:local', 'atilen-api:local') | Where-Object { $images -contains $_ } | Select-Object -First 1
            if (-not $image) { throw 'No encuentro la imagen tercer-tiempo-api:local ni atilen-api:local para copiar los volúmenes. Construye la nueva (docker compose build api) y vuelve a lanzar el script con -SkipDatabases -SkipFiles.' }
            foreach ($volume in $volumes) {
                $newVolume = 'atilen-' + $volume.Substring('tercer-tiempo-'.Length)
                if (docker volume ls -q --filter "name=^$newVolume$") {
                    Write-Warning "Ya existe el volumen ${newVolume}: no copio $volume encima."
                    continue
                }
                if ($PSCmdlet.ShouldProcess($volume, "copiar en $newVolume")) {
                    Invoke-Native { docker volume create $newVolume } "No se pudo crear $newVolume." | Out-Null
                    Invoke-Native {
                        docker run --rm --user 0 --entrypoint sh `
                            --mount "type=volume,source=$volume,target=/de,readonly" `
                            --mount "type=volume,source=$newVolume,target=/a" `
                            $image -c 'cp -a /de/. /a/'
                    } "No se pudo copiar $volume en $newVolume." | Out-Null
                    Write-Host "  $volume -> $newVolume" -ForegroundColor Green
                    $leftovers.Add("volumen $volume (copiado en $newVolume): docker volume rm $volume")
                }
            }
        }
        if (docker network ls -q --filter 'name=^tercer-tiempo-net$') { $leftovers.Add('red tercer-tiempo-net: docker network rm tercer-tiempo-net') }
        foreach ($oldImage in (docker images --format '{{.Repository}}:{{.Tag}}' | Where-Object { $_ -like 'tercer-tiempo-*' })) {
            $leftovers.Add("imagen ${oldImage}: docker image rm $oldImage")
        }
    }
}

# --- SQL Server -----------------------------------------------------------------------------------------------------
if (-not $SkipDatabases) {
    Write-Step "SQL Server ($SqlServer): bases de datos y login"
    if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) { throw 'No encuentro sqlcmd. Instálalo o lanza el script con -SkipDatabases y renombra las bases a mano.' }
    function Invoke-Sql([string]$Query) {
        $output = Invoke-Native { sqlcmd -S $SqlServer -E -C -b -h -1 -W -Q "SET NOCOUNT ON; $Query" } 'Falló la consulta a SQL Server:'
        return (@($output) -join ' ').Trim()
    }
    $databases = [ordered]@{
        'TercerTiempo'             = 'Atilen'
        'tercertiempo_DatosFake'   = 'atilen_DatosFake'
        'tercertiempo_DatosReales' = 'atilen_DatosReales'
        'tercertiempo_Piloto'      = 'atilen_Piloto'
    }
    foreach ($old in $databases.Keys) {
        $new = $databases[$old]
        $state = Invoke-Sql "SELECT CONCAT(CASE WHEN DB_ID(N'$old') IS NULL THEN 0 ELSE 1 END, CASE WHEN DB_ID(N'$new') IS NULL THEN 0 ELSE 1 END)"
        switch ($state) {
            '10' {
                if ($PSCmdlet.ShouldProcess($old, "renombrar la base a $new")) {
                    # Una sola conexión mientras se renombra; si algo falla, vuelve a admitir conexiones.
                    Invoke-Sql "BEGIN TRY ALTER DATABASE [$old] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; ALTER DATABASE [$old] MODIFY NAME = [$new]; ALTER DATABASE [$new] SET MULTI_USER; END TRY BEGIN CATCH IF DB_ID(N'$old') IS NOT NULL ALTER DATABASE [$old] SET MULTI_USER; THROW; END CATCH" | Out-Null
                    Write-Host "  $old -> $new" -ForegroundColor Green
                }
            }
            '11' { Write-Warning "Existen $old y ${new}: no toco ninguna. Si $new es una copia de prueba, bórrala y vuelve a lanzar el script." }
            '01' { Write-Host "  $new ya tiene el nombre nuevo" }
            default { Write-Host "  $old no existe en este SQL Server: nada que hacer" }
        }
    }
    $login = Invoke-Sql "SELECT CONCAT(CASE WHEN SUSER_ID(N'tercertiempo_app') IS NULL THEN 0 ELSE 1 END, CASE WHEN SUSER_ID(N'atilen_app') IS NULL THEN 0 ELSE 1 END)"
    if ($login -eq '10' -and $PSCmdlet.ShouldProcess('tercertiempo_app', 'renombrar el login a atilen_app (la contraseña no cambia)')) {
        Invoke-Sql 'ALTER LOGIN [tercertiempo_app] WITH NAME = [atilen_app]' | Out-Null
        Write-Host '  login tercertiempo_app -> atilen_app' -ForegroundColor Green
    } elseif ($login -eq '11') {
        Write-Warning 'Existen los logins tercertiempo_app y atilen_app: uso atilen_app y dejo el viejo (bórralo a mano si no hace falta).'
        $leftovers.Add('login tercertiempo_app de SQL Server')
    }
    if ((Invoke-Sql "SELECT CASE WHEN SUSER_ID(N'atilen_app') IS NULL THEN 0 ELSE 1 END") -eq '1') {
        foreach ($new in $databases.Values) {
            if ((Invoke-Sql "SELECT CASE WHEN DB_ID(N'$new') IS NULL THEN 0 ELSE 1 END") -ne '1') { continue }
            if ($PSCmdlet.ShouldProcess($new, 'pasar el usuario tercertiempo_app a atilen_app')) {
                Invoke-Sql "USE [$new]; IF USER_ID(N'tercertiempo_app') IS NOT NULL AND USER_ID(N'atilen_app') IS NULL ALTER USER [tercertiempo_app] WITH NAME = [atilen_app], LOGIN = [atilen_app];" | Out-Null
            }
        }
        if ((Invoke-Sql "SELECT CASE WHEN DB_ID(N'Atilen') IS NULL THEN 0 ELSE 1 END") -eq '1' -and $PSCmdlet.ShouldProcess('atilen_app', 'base por defecto: Atilen')) {
            Invoke-Sql 'ALTER LOGIN [atilen_app] WITH DEFAULT_DATABASE = [Atilen]' | Out-Null
        }
    }
}

# --- Ficheros de este equipo ----------------------------------------------------------------------------------------
if (-not $SkipFiles) {
    Write-Step 'Ficheros de este equipo'
    Move-FolderContents (Join-Path $env:LOCALAPPDATA 'TercerTiempo') (Join-Path $env:LOCALAPPDATA 'Atilen')

    $secrets = Join-Path $env:APPDATA 'Microsoft\UserSecrets'
    $oldSecrets = Join-Path $secrets 'tercer-tiempo-api'
    $newSecrets = Join-Path $secrets 'atilen-api'
    if (Test-Path -LiteralPath $oldSecrets) {
        if (Test-Path -LiteralPath $newSecrets) {
            Write-Warning "Ya existen los secretos ${newSecrets}: no copio los viejos encima."
        } elseif ($PSCmdlet.ShouldProcess($oldSecrets, "copiar los secretos de la API en $newSecrets")) {
            Copy-Item -LiteralPath $oldSecrets -Destination $newSecrets -Recurse
            Write-Host "  secretos de la API -> $newSecrets" -ForegroundColor Green
        }
        $leftovers.Add("secretos viejos de la API: $oldSecrets")
    }

    # Los .env sin versionar guardan nombres de volúmenes y bases (los versionados ya vienen cambiados).
    $envNames = @{ 'tercertiempo_' = 'atilen_'; 'tercer-tiempo-' = 'atilen-'; 'Database=TercerTiempo;' = 'Database=Atilen;' }
    foreach ($folder in @($backend, $frontend)) {
        if (-not (Test-Path -LiteralPath $folder)) { continue }
        $tracked = @(git -C $folder ls-files 2>$null)
        foreach ($file in (Get-ChildItem -LiteralPath $folder -Force -File -Filter '.env*')) {
            if ($tracked -contains $file.Name) { continue }
            Update-Names $file.FullName $envNames
        }
    }

    # Lo que no va en git se quedó en las carpetas viejas al fusionar. El entorno de Python (.venv) no se mueve: lleva
    # rutas absolutas dentro, y Start-Analyzer.ps1 crea uno nuevo con «uv sync».
    foreach ($kind in 'src', 'tests') {
        $root = Join-Path $backend $kind
        if (-not (Test-Path -LiteralPath $root)) { continue }
        foreach ($oldFolder in (Get-ChildItem -LiteralPath $root -Directory -Filter 'TercerTiempo.*')) {
            $newFolder = Join-Path $root ($oldFolder.Name -replace '^TercerTiempo\.', 'Atilen.')
            if (-not (Test-Path -LiteralPath $newFolder)) {
                Write-Warning "No existe ${newFolder}: ¿está fusionada la rama cambio-de-nombre-atilen? Dejo $($oldFolder.FullName)."
                continue
            }
            Move-FolderContents $oldFolder.FullName $newFolder -Skip @('bin', 'obj', '.venv', '__pycache__', '.pytest_cache', '*.egg-info')
        }
    }

    $launch = Join-Path $project '.claude\launch.json'
    if (Test-Path -LiteralPath $launch) { Update-Names $launch @{ 'TercerTiempo' = 'Atilen'; 'tercer-tiempo' = 'atilen' } }

    $oldManual = Join-Path $project 'Manual de uso de Tercer Tiempo.pdf'
    if (Test-Path -LiteralPath $oldManual) { $leftovers.Add("$oldManual (el nuevo es «Manual de uso de Atilen.pdf»)") }
}

Write-Host ''
Write-Host 'Hecho. Ahora: .\Start-Docker.ps1 -Environment FakeDatos y, en el frontal, .\Start-Docker.ps1 -Environment FakeDatos.' -ForegroundColor Green
if ($leftovers.Count -gt 0) {
    Write-Host 'Queda con el nombre viejo (se puede quitar cuando todo funcione):' -ForegroundColor Yellow
    $leftovers | ForEach-Object { Write-Host "  - $_" -ForegroundColor Yellow }
}
