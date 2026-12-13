# DeskHub Companion — Instalador de Inicializacao Automatica no Windows
# Cria atalho na pasta Inicializar (aparece no Gerenciador de Tarefas -> Aplicativos de inicializacao)
# e no Menu Iniciar do Windows, sem precisar de privilegios de Administrador.

param(
    [switch]$Uninstall,
    [switch]$Silent
)

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$VbsPath   = Join-Path $ScriptDir "Iniciar_DeskHub.vbs"
if (-not (Test-Path $VbsPath)) {
    $VbsPath = Join-Path $ScriptDir "Iniciar_DeskHub_v3.vbs"
}

$StartupDir   = [Environment]::GetFolderPath("Startup")
$StartMenuDir = Join-Path ([Environment]::GetFolderPath("Programs")) "DeskHub"
$StartupLnk   = Join-Path $StartupDir "DeskHub Companion.lnk"
$MenuLnk      = Join-Path $StartMenuDir "DeskHub Companion.lnk"
$UninstLnk    = Join-Path $StartMenuDir "Desinstalar DeskHub Auto-Inicio.lnk"

if ($Uninstall) {
    # Encerra processos ativos do DeskHub Companion
    Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'deskhub_companion|deskhub_v3_companion|ytm_esp_companion' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }

    if (Test-Path $StartupLnk)   { Remove-Item $StartupLnk -Force }
    if (Test-Path $StartMenuDir) { Remove-Item $StartMenuDir -Recurse -Force }

    Write-Host "DeskHub removido da inicializacao automatica e do Menu Iniciar."
    if (-not $Silent) {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show("DeskHub Companion foi removido da inicializacao automatica do Windows.", "DeskHub - Desinstalado") | Out-Null
    }
    exit 0
}

if (-not (Test-Path $VbsPath)) {
    Write-Error "Arquivo iniciador (.vbs) nao encontrado em $ScriptDir"
    exit 1
}

$Wsh = New-Object -ComObject WScript.Shell

# 1. Atalho em Startup (Inicializar automaticamente com o Windows -> visivel no Gerenciador de Tarefas!)
$sc1 = $Wsh.CreateShortcut($StartupLnk)
$sc1.TargetPath = "$env:SystemRoot\System32\wscript.exe"
$sc1.Arguments = "`"$VbsPath`""
$sc1.WorkingDirectory = $ScriptDir
$sc1.Description = "DeskHub PC Smart Display Companion (Inicializacao Automatica)"
$sc1.IconLocation = "$env:SystemRoot\System32\shell32.dll,15"
$sc1.Save()

# 2. Pasta e atalhos no Menu Iniciar do Windows (buscar "DeskHub")
if (-not (Test-Path $StartMenuDir)) { New-Item -ItemType Directory -Path $StartMenuDir -Force | Out-Null }

$sc2 = $Wsh.CreateShortcut($MenuLnk)
$sc2.TargetPath = "$env:SystemRoot\System32\wscript.exe"
$sc2.Arguments = "`"$VbsPath`""
$sc2.WorkingDirectory = $ScriptDir
$sc2.Description = "Abrir DeskHub PC Smart Display Companion"
$sc2.IconLocation = "$env:SystemRoot\System32\shell32.dll,15"
$sc2.Save()

$uninstBat = Join-Path $ScriptDir "Desinstalar_DeskHub_AutoInicio.bat"
if (Test-Path $uninstBat) {
    $sc3 = $Wsh.CreateShortcut($UninstLnk)
    $sc3.TargetPath = $uninstBat
    $sc3.WorkingDirectory = $ScriptDir
    $sc3.Description = "Remover DeskHub da inicializacao automatica"
    $sc3.IconLocation = "$env:SystemRoot\System32\shell32.dll,131"
    $sc3.Save()
}

Write-Host "INSTALL_OK"
Write-Host "STARTUP_LNK: $StartupLnk"
Write-Host "STARTMENU_LNK: $MenuLnk"

if (-not $Silent) {
    Start-Process wscript.exe -ArgumentList "`"$VbsPath`""
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show("DeskHub Companion instalado com sucesso!`n`n- Inicia automaticamente junto com o Windows (visivel em Gerenciador de Tarefas -> Aplicativos de inicializacao)`n- Disponivel no Menu Iniciar como 'DeskHub Companion'`n- Ja foi iniciado na bandeja do sistema!", "DeskHub - Instalacao Concluida") | Out-Null
}
