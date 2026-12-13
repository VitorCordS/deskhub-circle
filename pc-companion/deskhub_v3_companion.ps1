# DeskHub v3.0 Touch — PC Companion (Bandeja do Windows)
# Recursos adicionais v3.0 Touch:
#   - Recebe comandos diretos do Touch 2.4" (Play/Pause, Prev, Next -> teclas de midia nativas do Windows!)
#   - Recebe comandos Touch do Discord (Mutar Mic / Ensurdecer -> atalhos Ctrl+Shift+M / Ctrl+Shift+D)
#   - Capas de jogos Steam / PC Games em alta resolucao 100x100 RGB565!
#   - Atalhos para Pomodoro Focus e Calibracao Touch direto na bandeja

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Net.Http
Add-Type -AssemblyName Microsoft.VisualBasic

# ======================== Instancia Unica (Mutex) ========================
$script:CreatedNewMutex = $false
$script:SingleMutex = New-Object System.Threading.Mutex($true, "Global\DeskHubCompanionV30Mutex", [ref]$script:CreatedNewMutex)
if (-not $script:CreatedNewMutex) {
    exit 0
}

# Win32 Hotkeys globais + Emulador de teclas de midia/atalhos para comandos vindos do Touch!
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class DeskHubHotkeyWindow : NativeWindow, IDisposable {
    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const int WM_HOTKEY = 0x0312;
    public event Action<int> HotkeyPressed;

    public DeskHubHotkeyWindow() {
        CreateHandle(new CreateParams());
    }

    public static void TapKey(byte vk) {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public static void SendCtrlShiftKey(byte vk) {
        keybd_event(0x11, 0, 0, UIntPtr.Zero); // VK_CONTROL
        keybd_event(0x10, 0, 0, UIntPtr.Zero); // VK_SHIFT
        keybd_event(vk,   0, 0, UIntPtr.Zero);
        keybd_event(vk,   0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        keybd_event(0x10, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        keybd_event(0x11, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_HOTKEY && HotkeyPressed != null) {
            HotkeyPressed(m.WParam.ToInt32());
        }
        base.WndProc(ref m);
    }

    public void Dispose() {
        DestroyHandle();
    }
}
"@ -ReferencedAssemblies System.Windows.Forms

$ScriptDir  = Split-Path -Parent $MyInvocation.MyCommand.Path
$ConfigPath = Join-Path $ScriptDir "config.json"
$ToastPy    = Join-Path $ScriptDir "read_toasts.py"

$DefaultConfig = [ordered]@{
    espUrl              = "http://192.168.15.12"
    enableNotifications = $true
    enableActivity      = $true
    enableSysStats      = $true
    notifyDurationMs    = 5500
    ignoreApps          = @(
        "antigravity", "screensketch", "snippingtool",
        "shellexperiencehost", "systemsettings",
        "windows.systemtoast.securityandmaintenance", "microsoft.windows.explorer"
    )
}

if (Test-Path $ConfigPath) {
    try {
        $Loaded = Get-Content -Raw -Encoding UTF8 $ConfigPath | ConvertFrom-Json
        $Config = [ordered]@{
            espUrl              = if ($Loaded.espUrl) { $Loaded.espUrl.Trim().TrimEnd('/') } else { $DefaultConfig.espUrl }
            enableNotifications = if ($null -ne $Loaded.enableNotifications) { [bool]$Loaded.enableNotifications } else { $true }
            enableActivity      = if ($null -ne $Loaded.enableActivity) { [bool]$Loaded.enableActivity } else { $true }
            enableSysStats      = if ($null -ne $Loaded.enableSysStats) { [bool]$Loaded.enableSysStats } else { $true }
            notifyDurationMs    = if ($Loaded.notifyDurationMs) { [int]$Loaded.notifyDurationMs } else { 5500 }
            ignoreApps          = if ($Loaded.ignoreApps) { @($Loaded.ignoreApps) } else { $DefaultConfig.ignoreApps }
        }
    } catch {
        $Config = $DefaultConfig
    }
} else {
    $Config = $DefaultConfig
    ($Config | ConvertTo-Json -Depth 4) | Set-Content -Encoding UTF8 $ConfigPath
}

function Save-Config {
    ($Config | ConvertTo-Json -Depth 4) | Set-Content -Encoding UTF8 $ConfigPath
}

# Localiza Python 3 (do sistema ou o embutido do core ESP8266) para ler o SQLite de notificacoes
$PythonExe = $null
$PyCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Arduino15\packages\esp8266\tools\python3\3.7.2-post1\python3.exe"),
    (Get-Command python -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Get-Command python3 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue)
)
foreach ($cand in $PyCandidates) {
    if ($cand -and (Test-Path $cand) -and ($cand -notmatch "WindowsApps\\python")) {
        $PythonExe = $cand
        break
    }
}

$HasNvidiaSmi = [bool](Get-Command nvidia-smi -ErrorAction SilentlyContinue)
$CpuCounter = New-Object System.Diagnostics.PerformanceCounter("Processor", "% Processor Time", "_Total")
$null = $CpuCounter.NextValue()
$CompInfo = New-Object Microsoft.VisualBasic.Devices.ComputerInfo

$Http = New-Object System.Net.Http.HttpClient
$Http.Timeout = [TimeSpan]::FromMilliseconds(2200)

function To-AsciiSafe([string]$text) {
    if ([string]::IsNullOrWhiteSpace($text)) { return "" }
    $norm = $text.Normalize([System.Text.NormalizationForm]::FormD)
    $sb = New-Object System.Text.StringBuilder
    foreach ($ch in $norm.ToCharArray()) {
        $cat = [System.Globalization.CharUnicodeInfo]::GetUnicodeCategory($ch)
        if ($cat -ne [System.Globalization.UnicodeCategory]::NonSpacingMark) {
            $code = [int]$ch
            if ($code -ge 32 -and $code -le 126) { [void]$sb.Append($ch) }
            elseif ($ch -eq [char]0x2013 -or $ch -eq [char]0x2014) { [void]$sb.Append('-') }
            elseif ($ch -eq [char]0x2018 -or $ch -eq [char]0x2019) { [void]$sb.Append("'") }
            elseif ($ch -eq [char]0x201C -or $ch -eq [char]0x201D) { [void]$sb.Append('"') }
        }
    }
    return ([regex]::Replace($sb.ToString(), "\s+", " ")).Trim()
}

function Process-EspCommands([object]$cmdList) {
    if (-not $cmdList) { return }
    foreach ($cmd in @($cmdList)) {
        switch ([string]$cmd) {
            "media_playpause" { [DeskHubHotkeyWindow]::TapKey(0xB3) } # VK_MEDIA_PLAY_PAUSE
            "media_next"      { [DeskHubHotkeyWindow]::TapKey(0xB0) } # VK_MEDIA_NEXT_TRACK
            "media_prev"      { [DeskHubHotkeyWindow]::TapKey(0xB1) } # VK_MEDIA_PREV_TRACK
            "discord_mute"    { [DeskHubHotkeyWindow]::SendCtrlShiftKey(0x4D) } # Ctrl+Shift+M
            "discord_deafen"  { [DeskHubHotkeyWindow]::SendCtrlShiftKey(0x44) } # Ctrl+Shift+D
        }
    }
}

function Poll-TouchCommands {
    try {
        $resp = $Http.GetAsync("$($Config.espUrl)/commands").GetAwaiter().GetResult()
        if ($resp.IsSuccessStatusCode) {
            $txt = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $obj = $txt | ConvertFrom-Json
            if ($obj.commands -and $obj.commands.Count -gt 0) {
                Process-EspCommands $obj.commands
            }
        }
    } catch {}
}

function Send-EspJson([string]$path, [hashtable]$obj) {
    try {
        $json = $obj | ConvertTo-Json -Compress -Depth 5
        $content = New-Object System.Net.Http.StringContent($json, [System.Text.Encoding]::UTF8, "application/json")
        $resp = $Http.PostAsync("$($Config.espUrl)$path", $content).GetAwaiter().GetResult()
        if ($resp.IsSuccessStatusCode) {
            $txt = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            try {
                $parsed = $txt | ConvertFrom-Json
                if ($parsed.commands -and $parsed.commands.Count -gt 0) {
                    Process-EspCommands $parsed.commands
                }
            } catch {}
            return $txt
        }
    } catch {}
    return $null
}

function Send-EspView([string]$mode) {
    try {
        $resp = $Http.PostAsync("$($Config.espUrl)/view?mode=$mode", $null).GetAwaiter().GetResult()
        if ($resp.IsSuccessStatusCode) {
            return $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
    } catch {}
    return $null
}

function Send-EspCover([byte[]]$rgb565, [int]$size, [string]$hash) {
    if (-not $rgb565 -or $rgb565.Length -eq 0) { return }
    try {
        $mp = New-Object System.Net.Http.MultipartFormDataContent
        $bc = New-Object System.Net.Http.ByteArrayContent(,$rgb565)
        $bc.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse("application/octet-stream")
        $mp.Add($bc, "cover", "cover.rgb565")
        $resp = $Http.PostAsync("$($Config.espUrl)/cover?w=$size&h=$size&hash=$hash", $mp).GetAwaiter().GetResult()
        $null = $resp.IsSuccessStatusCode
    } catch {}
}

function Convert-BitmapToRgb565([System.Drawing.Bitmap]$srcBmp, [int]$size = 82, [bool]$padMode = $false) {
    $dstBmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($dstBmp)
    try {
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        if ($padMode) {
            $g.Clear([System.Drawing.Color]::FromArgb(14, 20, 32))
            $pad = 12
            $dstRect = New-Object System.Drawing.Rectangle($pad, $pad, $size - ($pad * 2), $size - ($pad * 2))
            $g.DrawImage($srcBmp, $dstRect)
        } else {
            $g.Clear([System.Drawing.Color]::Black)
            $minDim = [Math]::Min($srcBmp.Width, $srcBmp.Height)
            $sx = [int](($srcBmp.Width - $minDim) / 2)
            $sy = [int](($srcBmp.Height - $minDim) / 2)
            $srcRect = New-Object System.Drawing.Rectangle($sx, $sy, $minDim, $minDim)
            $dstRect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
            $g.DrawImage($srcBmp, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
        }
    } finally {
        $g.Dispose()
    }

    $out = New-Object byte[] ($size * $size * 2)
    $idx = 0
    for ($y = 0; $y -lt $size; $y++) {
        for ($x = 0; $x -lt $size; $x++) {
            $px = $dstBmp.GetPixel($x, $y)
            $rgb565 = (([int]$px.R -band 0xF8) -shl 8) -bor (([int]$px.G -band 0xFC) -shl 3) -bor ([int]$px.B -shr 3)
            $out[$idx++] = [byte](($rgb565 -shr 8) -band 0xFF)
            $out[$idx++] = [byte]($rgb565 -band 0xFF)
        }
    }
    $dstBmp.Dispose()
    return $out
}

function Convert-ImageFileToRgb565([string]$filePath, [int]$size = 82) {
    if (-not $filePath -or -not (Test-Path $filePath)) { return $null }
    try {
        $bytes = [System.IO.File]::ReadAllBytes($filePath)
        $ms = New-Object System.IO.MemoryStream(,$bytes)
        $srcBmp = New-Object System.Drawing.Bitmap($ms)
        try {
            return Convert-BitmapToRgb565 -srcBmp $srcBmp -size $size -padMode $false
        } finally {
            $srcBmp.Dispose()
            $ms.Dispose()
        }
    } catch {
        return $null
    }
}

function Convert-ImageUrlToRgb565([string[]]$urls, [int]$size = 82) {
    $dl = New-Object System.Net.Http.HttpClient
    $dl.Timeout = [TimeSpan]::FromSeconds(4)
    try {
        foreach ($url in $urls) {
            try {
                $bytes = $dl.GetByteArrayAsync($url).GetAwaiter().GetResult()
                if (-not $bytes -or $bytes.Length -lt 100) { continue }
                $ms = New-Object System.IO.MemoryStream(,$bytes)
                $srcBmp = New-Object System.Drawing.Bitmap($ms)
                try {
                    return Convert-BitmapToRgb565 -srcBmp $srcBmp -size $size -padMode $false
                } finally {
                    $srcBmp.Dispose()
                    $ms.Dispose()
                }
            } catch {}
        }
    } finally {
        $dl.Dispose()
    }
    return $null
}

function Convert-ExeIconToRgb565([string]$exePath, [int]$size = 82) {
    if (-not $exePath -or -not (Test-Path $exePath)) { return $null }
    try {
        $ico = [System.Drawing.Icon]::ExtractAssociatedIcon($exePath)
        if (-not $ico) { return $null }
        $bmp = $ico.ToBitmap()
        try {
            return Convert-BitmapToRgb565 -srcBmp $bmp -size $size -padMode $true
        } finally {
            $bmp.Dispose()
            $ico.Dispose()
        }
    } catch {
        return $null
    }
}

# ======================== Detector de Jogos (Steam + Jogos PC) ========================
$script:GameCache = @{ key = ""; title = ""; platform = ""; rgb565 = $null; hash = ""; startedAt = $null }

$script:KnownPcGames = @(
    @{ proc = "VALORANT-Win64-Shipping";     title = "VALORANT";            platform = "Riot Games" },
    @{ proc = "League of Legends";           title = "League of Legends";   platform = "Riot Games" },
    @{ proc = "FortniteClient-Win64-Shipping"; title = "Fortnite";          platform = "Epic Games" },
    @{ proc = "RobloxPlayerBeta";            title = "Roblox";              platform = "Roblox" },
    @{ proc = "FiveM_GTAProcess";            title = "FiveM (GTA RP)";      platform = "FiveM" },
    @{ proc = "FiveM";                       title = "FiveM (GTA RP)";      platform = "FiveM" },
    @{ proc = "GTA5";                        title = "Grand Theft Auto V";  platform = "Rockstar" },
    @{ proc = "Minecraft.Windows";           title = "Minecraft Bedrock";   platform = "PC Game" },
    @{ proc = "GenshinImpact";               title = "Genshin Impact";      platform = "HoYoverse" },
    @{ proc = "StarRail";                    title = "Honkai: Star Rail";   platform = "HoYoverse" },
    @{ proc = "RocketLeague";                title = "Rocket League";       platform = "Epic Games" },
    @{ proc = "r5apex";                      title = "Apex Legends";        platform = "EA / PC" },
    @{ proc = "Overwatch";                   title = "Overwatch 2";         platform = "Battle.net" },
    @{ proc = "cod";                         title = "Call of Duty";        platform = "PC Game" },
    @{ proc = "Cyberpunk2077";               title = "Cyberpunk 2077";      platform = "PC Game" },
    @{ proc = "eldenring";                   title = "Elden Ring";          platform = "PC Game" },
    @{ proc = "FC25";                        title = "EA SPORTS FC 25";     platform = "EA App" },
    @{ proc = "FC24";                        title = "EA SPORTS FC 24";     platform = "EA App" },
    @{ proc = "EscapeFromTarkov";            title = "Escape from Tarkov";  platform = "PC Game" },
    @{ proc = "DeadByDaylight-Win64-Shipping"; title = "Dead by Daylight";  platform = "PC Game" },
    @{ proc = "RainbowSix";                  title = "Rainbow Six Siege";   platform = "Ubisoft" },
    @{ proc = "cs2";                         title = "Counter-Strike 2";    platform = "Steam" },
    @{ proc = "dota2";                       title = "Dota 2";              platform = "Steam" },
    @{ proc = "Terraria";                    title = "Terraria";            platform = "PC Game" },
    @{ proc = "Stardew Valley";              title = "Stardew Valley";      platform = "PC Game" },
    @{ proc = "hollow_knight";               title = "Hollow Knight";       platform = "PC Game" },
    @{ proc = "Wow";                         title = "World of Warcraft";   platform = "Battle.net" },
    @{ proc = "Diablo IV";                   title = "Diablo IV";           platform = "Battle.net" },
    @{ proc = "osu!";                        title = "osu!";                platform = "PC Game" },
    @{ proc = "factorio";                    title = "Factorio";            platform = "PC Game" }
)

function Get-SteamInstallPath {
    try {
        $p = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
        if ($p) { return ($p -replace '/', '\') }
    } catch {}
    return $null
}

function Get-SteamGameName([int]$appId, [string]$steamPath) {
    try {
        if ($steamPath) {
            $libs = @($steamPath)
            $vdf = Join-Path $steamPath "steamapps\libraryfolders.vdf"
            if (Test-Path $vdf) {
                $vdfText = Get-Content -Raw $vdf
                foreach ($m in [regex]::Matches($vdfText, '"path"\s+"([^"]+)"')) {
                    $libs += ($m.Groups[1].Value -replace '\\\\', '\')
                }
            }
            foreach ($lib in ($libs | Select-Object -Unique)) {
                $acf = Join-Path $lib "steamapps\appmanifest_$appId.acf"
                if (Test-Path $acf) {
                    $acfText = Get-Content -Raw -Encoding UTF8 $acf
                    $nm = [regex]::Match($acfText, '"name"\s+"([^"]+)"')
                    if ($nm.Success) { return $nm.Groups[1].Value }
                }
            }
        }
    } catch {}

    try {
        $r = Invoke-RestMethod -Uri "https://store.steampowered.com/api/appdetails?appids=$appId" -TimeoutSec 4
        $entry = $r."$appId"
        if ($entry -and $entry.success -and $entry.data.name) {
            return [string]$entry.data.name
        }
    } catch {}

    return "Steam Game #$appId"
}

function Get-SteamLocalCoverRgb565([int]$appId, [string]$steamPath) {
    if (-not $steamPath) { return $null }
    $cacheDir = Join-Path $steamPath "appcache\librarycache"
    if (-not (Test-Path $cacheDir)) { return $null }
    $candidates = @(
        (Join-Path $cacheDir "${appId}_library_600x900.jpg"),
        (Join-Path $cacheDir "${appId}_header.jpg"),
        (Join-Path $cacheDir "${appId}_icon.jpg"),
        (Join-Path $cacheDir "$appId\library_600x900.jpg"),
        (Join-Path $cacheDir "$appId\header.jpg")
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) {
            $rgb = Convert-ImageFileToRgb565 -filePath $c -size 100
            if ($rgb) { return $rgb }
        }
    }
    return $null
}

function Get-GameActivity {
    try {
        # 1. Prioridade para Steam RunningAppID (nome exato + capa oficial da loja/cache local)
        $reg = Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue
        $appId = [int]($reg.RunningAppID)
        if ($appId -gt 0) {
            $key = "steam_$appId"
            if ($script:GameCache.key -ne $key) {
                $steamPath = Get-SteamInstallPath
                $name = Get-SteamGameName $appId $steamPath
                $rgb = Get-SteamLocalCoverRgb565 $appId $steamPath
                if (-not $rgb) {
                    $artUrls = @(
                        "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/$appId/library_600x900.jpg",
                        "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/$appId/header.jpg",
                        "https://cdn.cloudflare.steamstatic.com/steam/apps/$appId/header.jpg"
                    )
                    $rgb = Convert-ImageUrlToRgb565 -urls $artUrls -size 100
                }
                $script:GameCache = @{
                    key       = $key
                    title     = $name
                    platform  = "Steam"
                    rgb565    = $rgb
                    hash      = $key
                    startedAt = Get-Date
                }
            }
            $elapsed = [int]((Get-Date) - $script:GameCache.startedAt).TotalSeconds
            return @{
                active    = $true
                title     = To-AsciiSafe $script:GameCache.title
                platform  = "Steam"
                elapsed   = $elapsed
                coverHash = if ($script:GameCache.rgb565) { $script:GameCache.hash } else { "" }
                rgb565    = $script:GameCache.rgb565
            }
        }

        # 2. Jogos PC fora da Steam (Valorant, LoL, Minecraft, Fortnite, GTA/FiveM, etc.)
        $allProcs = Get-Process -ErrorAction SilentlyContinue
        $matchedProc = $null
        $matchedEntry = $null

        foreach ($entry in $script:KnownPcGames) {
            $p = $allProcs | Where-Object { $_.ProcessName -ieq $entry.proc } | Select-Object -First 1
            if ($p) {
                $matchedProc = $p
                $matchedEntry = $entry
                break
            }
        }

        # Caso especial: Minecraft Java (javaw com titulo Minecraft)
        if (-not $matchedProc) {
            $mc = $allProcs | Where-Object { $_.ProcessName -ieq "javaw" -and $_.MainWindowTitle -match "Minecraft" } | Select-Object -First 1
            if ($mc) {
                $matchedProc = $mc
                $matchedEntry = @{ proc = "javaw_mc"; title = "Minecraft Java"; platform = "Minecraft" }
            }
        }

        if ($matchedProc -and $matchedEntry) {
            $safeKey = "game_" + ([regex]::Replace($matchedEntry.proc.ToLower(), "[^a-z0-9]", ""))
            if ($script:GameCache.key -ne $safeKey) {
                $exePath = $null
                try { $exePath = $matchedProc.MainModule.FileName } catch {}
                $rgb = Convert-ExeIconToRgb565 -exePath $exePath -size 100
                $script:GameCache = @{
                    key       = $safeKey
                    title     = $matchedEntry.title
                    platform  = $matchedEntry.platform
                    rgb565    = $rgb
                    hash      = $safeKey
                    startedAt = Get-Date
                }
            }
            $elapsed = [int]((Get-Date) - $script:GameCache.startedAt).TotalSeconds
            return @{
                active    = $true
                title     = To-AsciiSafe $script:GameCache.title
                platform  = To-AsciiSafe $script:GameCache.platform
                elapsed   = $elapsed
                coverHash = if ($script:GameCache.rgb565) { $script:GameCache.hash } else { "" }
                rgb565    = $script:GameCache.rgb565
            }
        }

        $script:GameCache.key = ""
        $script:GameCache.startedAt = $null
        return $null
    } catch {
        return $null
    }
}

# ======================== Detector de Call no Discord (Voz + Camera + Titulo Persistente) ========================
$script:DiscordCallStart = $null
$script:LastDiscordChannel = "Canal de Voz"
$script:LastDiscordServer  = "Discord"

function Test-CapabilityActive([string]$capName, [string]$regexFilter) {
    $roots = @(
        "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\$capName\NonPackaged",
        "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\$capName"
    )
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        $items = Get-ChildItem $root -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -match $regexFilter }
        foreach ($it in $items) {
            $props = Get-ItemProperty $it.PSPath -ErrorAction SilentlyContinue
            if ($null -ne $props.LastUsedTimeStart -and [long]$props.LastUsedTimeStart -gt 0 -and [long]$props.LastUsedTimeStop -eq 0) {
                return $true
            }
        }
    }
    return $false
}

function Get-DiscordCallActivity {
    try {
        # Confirma que ha processo do Discord/Vesktop/Legcord rodando (evita falso positivo de registro antigo)
        $discordProcs = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(Discord|Vesktop|Legcord)' }
        if (-not $discordProcs) {
            $script:DiscordCallStart = $null
            return $null
        }

        $inCall = Test-CapabilityActive -capName "microphone" -regexFilter 'Discord|Vesktop|Legcord'
        if (-not $inCall) {
            $script:DiscordCallStart = $null
            return $null
        }

        $camActive = Test-CapabilityActive -capName "webcam" -regexFilter 'Discord|Vesktop|Legcord'

        if (-not $script:DiscordCallStart) {
            $script:DiscordCallStart = Get-Date
            $script:LastDiscordChannel = "Canal de Voz"
            $script:LastDiscordServer  = "Discord"
        }
        $elapsed = [int]((Get-Date) - $script:DiscordCallStart).TotalSeconds

        # Extrai canal e servidor da janela do Discord (mantem o ultimo conhecido quando minimizado pra bandeja!)
        $winProc = $discordProcs | Where-Object { -not [string]::IsNullOrWhiteSpace($_.MainWindowTitle) } | Select-Object -First 1
        if ($winProc -and $winProc.MainWindowTitle) {
            $raw = $winProc.MainWindowTitle.Trim()
            # Remove bolinha de notificacao ou contador tipo "(3) "
            $raw = [regex]::Replace($raw, '^(\(\d+\)\s*|•\s*)', '').Trim()
            # Remove sufixo " - Discord" / " - Vesktop"
            $raw = [regex]::Replace($raw, '\s*-\s*(Discord|Vesktop|Legcord)\s*$', '').Trim()
            $raw = [regex]::Replace($raw, '^(Discord|Vesktop|Legcord)\s*\|\s*', '').Trim()

            if ($raw -and $raw -notmatch '^(Discord|Vesktop|Legcord)$') {
                if ($raw -match '^(.+?)\s*\|\s*(.+)$') {
                    $script:LastDiscordChannel = $Matches[1].Trim()
                    $script:LastDiscordServer  = $Matches[2].Trim()
                } elseif ($raw -match '^(.+?)\s+-\s+(.+)$') {
                    $script:LastDiscordChannel = $Matches[1].Trim()
                    $script:LastDiscordServer  = $Matches[2].Trim()
                } else {
                    $script:LastDiscordChannel = $raw
                    if ($raw.StartsWith("@")) {
                        $script:LastDiscordServer = "Chamada Privada"
                    } else {
                        $script:LastDiscordServer = "Discord"
                    }
                }
            }
        }

        return @{
            active  = $true
            channel = To-AsciiSafe $script:LastDiscordChannel
            server  = To-AsciiSafe $script:LastDiscordServer
            cam     = $camActive
            elapsed = $elapsed
        }
    } catch {
        return $null
    }
}

# ======================== Monitor de Notificacoes do Windows ========================
$script:LastToastTime = 0
if ($PythonExe -and (Test-Path $ToastPy)) {
    try {
        $initOut = & $PythonExe $ToastPy 0 2>$null
        $parsed = $initOut | ConvertFrom-Json
        if ($parsed.latestTime) { $script:LastToastTime = [long]$parsed.latestTime }
    } catch {}
}

function Map-ToastApp([string]$appId) {
    $low = ($appId + "").ToLower()
    if ($low -match "discord|vesktop") { return @{ key = "discord";  name = "Discord" } }
    if ($low -match "steam")           { return @{ key = "steam";    name = "Steam" } }
    if ($low -match "whatsapp")        { return @{ key = "whatsapp"; name = "WhatsApp" } }
    if ($low -match "telegram")        { return @{ key = "windows";  name = "Telegram" } }
    $short = ($appId -split '[\\!.]')[-1]
    if (-not $short) { $short = "Windows" }
    return @{ key = "windows"; name = (To-AsciiSafe $short) }
}

function Poll-WindowsNotifications {
    if (-not $Config.enableNotifications -or -not $PythonExe -or -not (Test-Path $ToastPy)) { return }
    try {
        $raw = & $PythonExe $ToastPy $script:LastToastTime 2>$null
        if (-not $raw) { return }
        $items = $raw | ConvertFrom-Json
        if (-not $items) { return }
        foreach ($it in @($items)) {
            if ([long]$it.arrivalTime -gt $script:LastToastTime) {
                $script:LastToastTime = [long]$it.arrivalTime
            }
            $lowId = ($it.appId + "").ToLower()
            $ignored = $false
            foreach ($ig in $Config.ignoreApps) {
                if ($ig -and $lowId.Contains($ig.ToLower())) { $ignored = $true; break }
            }
            if ($ignored) { continue }

            $mapped = Map-ToastApp $it.appId
            $null = Send-EspJson "/notify" @{
                app        = $mapped.key
                appName    = $mapped.name
                title      = To-AsciiSafe ([string]$it.title)
                body       = To-AsciiSafe ([string]$it.body)
                durationMs = [int]$Config.notifyDurationMs
            }
        }
    } catch {}
}

# ======================== Telemetria Pura (CPU / RAM / GPU) ========================
function Poll-SysStats {
    if (-not $Config.enableSysStats) { return }
    try {
        $cpu = [int][Math]::Round($CpuCounter.NextValue())
        $totalMem = [double]$CompInfo.TotalPhysicalMemory
        $availMem = [double]$CompInfo.AvailablePhysicalMemory
        $ram = if ($totalMem -gt 0) { [int][Math]::Round((($totalMem - $availMem) / $totalMem) * 100.0) } else { 0 }

        $gpu = 0
        $gpuTemp = 0
        if ($HasNvidiaSmi) {
            $smi = (& nvidia-smi --query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
            if ($smi -and $smi -match '(\d+)\s*,\s*(\d+)') {
                $gpu = [int]$Matches[1]
                $gpuTemp = [int]$Matches[2]
            }
        }

        # Telemetria pura: NUNCA envia forceView (troca de tela ocorre so via /view!)
        $null = Send-EspJson "/sysstats" @{
            cpu     = [Math]::Min(100, [Math]::Max(0, $cpu))
            ram     = [Math]::Min(100, [Math]::Max(0, $ram))
            gpu     = [Math]::Min(100, [Math]::Max(0, $gpu))
            gpuTemp = $gpuTemp
        }
    } catch {}
}

# ======================== Envio Simultaneo de Discord + Jogo ========================
$script:LastHadDiscord = $false
$script:LastHadGame    = $false

function Poll-Activity {
    if (-not $Config.enableActivity) {
        if ($script:LastHadDiscord -or $script:LastHadGame) {
            $null = Send-EspJson "/activity" @{
                discord = @{ active = $false }
                game    = @{ active = $false }
            }
            $script:LastHadDiscord = $false
            $script:LastHadGame    = $false
        }
        return
    }

    $dc = Get-DiscordCallActivity
    $gm = Get-GameActivity

    $hasDc = ($null -ne $dc)
    $hasGm = ($null -ne $gm)

    if ($hasDc -or $hasGm -or $script:LastHadDiscord -or $script:LastHadGame) {
        $payload = @{
            discord = if ($hasDc) {
                @{
                    active  = $true
                    channel = $dc.channel
                    server  = $dc.server
                    cam     = [bool]$dc.cam
                    elapsed = [int]$dc.elapsed
                }
            } else { @{ active = $false } }
            game = if ($hasGm) {
                @{
                    active    = $true
                    title     = $gm.title
                    platform  = $gm.platform
                    elapsed   = [int]$gm.elapsed
                    coverHash = $gm.coverHash
                    coverSize = 100
                }
            } else { @{ active = $false } }
        }

        $respText = Send-EspJson "/activity" $payload
        $script:LastHadDiscord = $hasDc
        $script:LastHadGame    = $hasGm

        if ($hasGm -and $gm.rgb565 -and $respText) {
            try {
                $respObj = $respText | ConvertFrom-Json
                if ($respObj.needCover) {
                    Send-EspCover -rgb565 $gm.rgb565 -size 100 -hash $gm.coverHash
                }
            } catch {}
        }
    }
}

function Send-CatAction([string]$action) {
    try {
        $null = $Http.PostAsync("$($Config.espUrl)/cat?action=$action", $null).GetAwaiter().GetResult()
    } catch {}
}

# ======================== Bandeja do Sistema (DeskHub v2.5) ========================
$IconBmp = New-Object System.Drawing.Bitmap(16, 16)
$g = [System.Drawing.Graphics]::FromImage($IconBmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0, 188, 255))), 1, 1, 14, 14)
$g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 16, 20, 30))), 4, 4, 8, 6)
$g.FillRectangle([System.Drawing.Brushes]::LimeGreen, 5, 7, 2, 2)
$g.FillRectangle([System.Drawing.Brushes]::Gold, 7, 5, 2, 4)
$g.FillRectangle([System.Drawing.Brushes]::White, 9, 6, 2, 3)
$g.FillRectangle([System.Drawing.Brushes]::White, 6, 11, 4, 1)
$g.Dispose()
$TrayIconObj = [System.Drawing.Icon]::FromHandle($IconBmp.GetHicon())

$Tray = New-Object System.Windows.Forms.NotifyIcon
$Tray.Icon = $TrayIconObj
$Tray.Text = "DeskHub v3.0 Touch Companion ($($Config.espUrl))"
$Tray.Visible = $true

# Duplo clique no icone da bandeja troca de tela de forma limpa!
$Tray.Add_DoubleClick({
    $null = Send-EspView "next"
})

$Menu = New-Object System.Windows.Forms.ContextMenuStrip

$ItemTitle = $Menu.Items.Add("DeskHub v3.0 Touch (320x240)")
$ItemTitle.Enabled = $false
$null = $Menu.Items.Add("-")

# Submenu Trocar Tela (controle direto e sem flicker)
$ViewMenu = New-Object System.Windows.Forms.ToolStripMenuItem("Trocar Tela do Visor")
$null = $ViewMenu.DropDownItems.Add("Proxima tela (Ctrl+Alt+T)",                 $null, { $null = Send-EspView "next" })
$null = $ViewMenu.DropDownItems.Add("Automatico (Musica > Discord > Jogo)",      $null, { $null = Send-EspView "auto" })
$null = $ViewMenu.DropDownItems.Add("Monitor de PC (Ctrl+Alt+P)",                $null, { $null = Send-EspView "toggle_sys" })
$null = $ViewMenu.DropDownItems.Add("Timer Pomodoro (Foco 25m/5m)",              $null, { $null = Send-EspView "pomodoro" })
$null = $ViewMenu.DropDownItems.Add("Galeria de Wallpapers (SD Card)",           $null, { $null = Send-EspView "gallery" })
$null = $ViewMenu.DropDownItems.Add("Relogio + Clima + Gato Touch",              $null, { $null = Send-EspView "clock" })
$null = $ViewMenu.DropDownItems.Add("Forcar Discord (se em call)",               $null, { $null = Send-EspView "discord" })
$null = $ViewMenu.DropDownItems.Add("Forcar Jogo (se jogando)",                  $null, { $null = Send-EspView "game" })
$null = $ViewMenu.DropDownItems.Add("Abrir Menu Rapido na tela",                 $null, { $null = Send-EspView "menu" })
$null = $ViewMenu.DropDownItems.Add("Calibrar Touch (2 cantos)",                 $null, { $null = Send-EspView "calibrate" })
$null = $Menu.Items.Add($ViewMenu)

# Submenu do Gato
$CatMenu = New-Object System.Windows.Forms.ToolStripMenuItem("Interagir com o Gato")
$null = $CatMenu.DropDownItems.Add("Fazer carinho (Ctrl+Alt+C)", $null, { Send-CatAction "pet" })
$null = $CatMenu.DropDownItems.Add("Dar peixinho (Snack!)",      $null, { Send-CatAction "eat" })
$null = $CatMenu.DropDownItems.Add("Chamar / Miau (Ctrl+Alt+M)", $null, { Send-CatAction "call" })
$null = $CatMenu.DropDownItems.Add("Jogar bolinha (Ctrl+Alt+B)", $null, { Send-CatAction "play" })
$null = $CatMenu.DropDownItems.Add("Soltar borboleta",           $null, { Send-CatAction "butterfly" })
$null = $CatMenu.DropDownItems.Add("Dar girada 360",             $null, { Send-CatAction "spin" })
$null = $CatMenu.DropDownItems.Add("Colocar pra dormir",         $null, { Send-CatAction "sleep" })
$null = $Menu.Items.Add($CatMenu)

$null = $Menu.Items.Add("-")

$ItemNotif = New-Object System.Windows.Forms.ToolStripMenuItem("Notificacoes do PC (Discord/Steam/etc.)")
$ItemNotif.CheckOnClick = $true
$ItemNotif.Checked = [bool]$Config.enableNotifications
$ItemNotif.Add_Click({
    $Config.enableNotifications = $ItemNotif.Checked
    Save-Config
})
$null = $Menu.Items.Add($ItemNotif)

$ItemAct = New-Object System.Windows.Forms.ToolStripMenuItem("Detectar Discord & Jogos (Prioridade)")
$ItemAct.CheckOnClick = $true
$ItemAct.Checked = [bool]$Config.enableActivity
$ItemAct.Add_Click({
    $Config.enableActivity = $ItemAct.Checked
    Save-Config
    Poll-Activity
})
$null = $Menu.Items.Add($ItemAct)

$null = $Menu.Items.Add("-")

$TestMenu = New-Object System.Windows.Forms.ToolStripMenuItem("Testar Notificacao")
$null = $TestMenu.DropDownItems.Add("Simular Discord", $null, {
    $null = Send-EspJson "/notify" @{ app = "discord"; appName = "Discord"; title = "Amigo"; body = "Bora jogar agora? Call aberta!"; durationMs = 5000 }
})
$null = $TestMenu.DropDownItems.Add("Simular Steam", $null, {
    $null = Send-EspJson "/notify" @{ app = "steam"; appName = "Steam"; title = "Convite de jogo"; body = "Te convidou para jogar agora"; durationMs = 5000 }
})
$null = $Menu.Items.Add($TestMenu)

$null = $Menu.Items.Add("Alterar IP do ESP...", $null, {
    $newUrl = [Microsoft.VisualBasic.Interaction]::InputBox("Informe o endereco do ESP8266:", "DeskHub Companion", $Config.espUrl)
    if (-not [string]::IsNullOrWhiteSpace($newUrl)) {
        $clean = $newUrl.Trim().TrimEnd('/')
        if ($clean -notmatch '^https?://') { $clean = "http://$clean" }
        $Config.espUrl = $clean
        $Tray.Text = "DeskHub Companion v2.5 ($($Config.espUrl))"
        Save-Config
    }
})

$null = $Menu.Items.Add("-")
$null = $Menu.Items.Add("Sair", $null, {
    $Tray.Visible = $false
    [System.Windows.Forms.Application]::Exit()
})

$Tray.ContextMenuStrip = $Menu

# Registra atalhos globais com MOD_NOREPEAT (0x4000 | MOD_ALT 1 | MOD_CONTROL 2 = 0x4003)
$MOD_CTRL_ALT_NOREPEAT = [uint32]0x4003
$HkWin = New-Object DeskHubHotkeyWindow
$null = [DeskHubHotkeyWindow]::RegisterHotKey($HkWin.Handle, 1, $MOD_CTRL_ALT_NOREPEAT, [int][System.Windows.Forms.Keys]::C) # Ctrl+Alt+C -> Carinho
$null = [DeskHubHotkeyWindow]::RegisterHotKey($HkWin.Handle, 2, $MOD_CTRL_ALT_NOREPEAT, [int][System.Windows.Forms.Keys]::M) # Ctrl+Alt+M -> Miau
$null = [DeskHubHotkeyWindow]::RegisterHotKey($HkWin.Handle, 3, $MOD_CTRL_ALT_NOREPEAT, [int][System.Windows.Forms.Keys]::B) # Ctrl+Alt+B -> Bolinha
$null = [DeskHubHotkeyWindow]::RegisterHotKey($HkWin.Handle, 4, $MOD_CTRL_ALT_NOREPEAT, [int][System.Windows.Forms.Keys]::P) # Ctrl+Alt+P -> Monitor PC
$null = [DeskHubHotkeyWindow]::RegisterHotKey($HkWin.Handle, 5, $MOD_CTRL_ALT_NOREPEAT, [int][System.Windows.Forms.Keys]::T) # Ctrl+Alt+T -> Trocar Tela

$script:LastHotkeyAt = [DateTime]::MinValue

$HkWin.add_HotkeyPressed({
    param($id)
    $now = Get-Date
    if (($now - $script:LastHotkeyAt).TotalMilliseconds -lt 420) { return }
    $script:LastHotkeyAt = $now

    switch ($id) {
        1 { Send-CatAction "pet" }
        2 { Send-CatAction "call" }
        3 { Send-CatAction "play" }
        4 { $null = Send-EspView "toggle_sys" }
        5 { $null = Send-EspView "next" }
    }
})

# Timer rapido (450ms) para resposta quase instantanea dos botoes Touch (Play/Pause/Next/Mute)
$Timer = New-Object System.Windows.Forms.Timer
$Timer.Interval = 450
$script:TickCount = 0
$Timer.Add_Tick({
    $script:TickCount++
    Poll-TouchCommands
    if (($script:TickCount % 4) -eq 0) {
        Poll-WindowsNotifications
        Poll-SysStats
    }
    if (($script:TickCount % 8) -eq 2) {
        Poll-Activity
    }
})
$Timer.Start()

$Tray.ShowBalloonTip(2500, "DeskHub v3.0 Touch", "Ativo! Suporte completo a gestos/botoes Touch 2.4"", midia nativa, Discord e jogos.", [System.Windows.Forms.ToolTipIcon]::Info)

try {
    [System.Windows.Forms.Application]::Run()
} finally {
    $Timer.Stop()
    for ($i = 1; $i -le 5; $i++) { $null = [DeskHubHotkeyWindow]::UnregisterHotKey($HkWin.Handle, $i) }
    $HkWin.Dispose()
    $Tray.Dispose()
    $Http.Dispose()
    try { $script:SingleMutex.ReleaseMutex() } catch {}
    $script:SingleMutex.Dispose()
}
