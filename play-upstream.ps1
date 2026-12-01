[CmdletBinding()]
param([switch]$CheckOnly, [string]$GamePath, [switch]$SelectPlayerA, [switch]$TraceInput, [switch]$NativeMouseOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$profile = Get-Content -LiteralPath (Join-Path $root 'profile.json') -Raw | ConvertFrom-Json
if ($profile.Release -cne 'v2026.11.28.01' -or $profile.Mode -cnotin @('SeriesSNative','SeriesXQuality','DockColors')) {
    throw 'Expected a supported November 28 profile.'
}
$native = $profile.Mode -ceq 'SeriesSNative'
$dock = $profile.Mode -ceq 'DockColors'
if ($SelectPlayerA -and !$dock) { throw 'Automatic Player A selection belongs to the Dock Colors profile.' }
$console = if ($native) {'series-s'} else {'series-x'}
$dlss = if ($native) {'dlaa'} else {'quality'}
$sPicture = if ($native) {'1080'} else {'720'}
$runtime = Join-Path $root 'runtime'
$exe = Join-Path $runtime 'nandomneto.exe'
$sdk = Join-Path $runtime 'nvidia-sdk/Streamline/bin/x64'
$nickname = Join-Path $root 'Watch-VictoryNickname.ps1'
$mouseScript = Join-Path $root 'pc-controls/Start-GameMouse.ps1'
$clientLibrary = Join-Path $root 'pc-controls/vendor/ViGEmClient.dll'
$clientSha256 = '00303F99E1968D523FBD08A7C691D60D145B7335059EC593947841D124C10875'
if (!$NativeMouseOnly) {
    foreach ($file in @('Start-GameMouse.ps1','MouseCamera.cs','GameMouseWindow.cs','Bindings.cs','BindingInput.cs','BindingHooks.cs','bindings.ini','Editar atalhos no Bloco de Notas.cmd','VirtualGamepad.cs','vendor/ViGEmClient.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path (Split-Path $mouseScript) $file) -PathType Leaf)) {
            throw "Missing mouse helper file: $file"
        }
    }
    if ((Get-FileHash -LiteralPath $clientLibrary).Hash -ne $clientSha256) { throw 'Mouse client checksum mismatch.' }
}
$game = if ($GamePath) {(Resolve-Path -LiteralPath $GamePath).Path} else {Join-Path $root $profile.Game}
if (!(Test-Path -LiteralPath $game -PathType Leaf)) { throw "Game executable missing: $game" }
if ((Get-FileHash -LiteralPath $exe).Hash -ne '49CEBC4FAC51CEDE9C8CCA151C37F34C82D4733AA95093AB3BEA9AF9D60FBB33') {throw 'Renderer digest differs from the official release.'}
if ((Get-FileHash -LiteralPath $nickname).Hash -ne '3F7164C36B8D6756503E35A8CD352CDF56DB4B1325F15E732E75C5A86B7B5382') {throw 'Window nickname helper differs from the verified copy.'}
$manifest = Join-Path $runtime 'SDK-SHA256SUMS.txt'
if ((Get-FileHash -LiteralPath $manifest).Hash -ne 'A179D5F7F8A352CC17DE275557E9AF6FEDDB14334CB9044E28F8185CD0038659') {throw 'Unexpected SDK manifest.'}
foreach ($line in [IO.File]::ReadAllLines($manifest)) {
    if ($line -match '^([a-fA-F0-9]{64})  (nvidia-sdk/.+)$') {
        $file = Join-Path $runtime $Matches[2]
        $expected = $Matches[1]
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or ($CheckOnly -and (Get-FileHash -LiteralPath $file).Hash -ne $expected)) {throw "SDK verification failed: $file"}
    }
}
foreach ($relative in @('.','data','data/7952987A','data/7952987A/saves','cache','localappdata','localappdata/victory','localappdata/victory/logs')) {
    $dir = Join-Path $root $relative
    if (!(Test-Path -LiteralPath $dir)) { [void][IO.Directory]::CreateDirectory($dir) }
    if (!(Test-Path -LiteralPath $dir -PathType Container) -or ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw "Expected a private directory: $dir"}
}
$switches = @('VICTORY_FAST_CORES=1','VICTORY_FPS_LINE=0','VICTORY_FAULT_UNLOCKED=1','VICTORY_GUARD_HOT=50','VICTORY_WARMUP_RESTART=0')
if ($dock) {
    $switches += @('VICTORY_AMBIENT=0.8','VICTORY_TEXTURE_STAGE_MS=16')
} else {
    $switches += 'VICTORY_AMBIENT=constant:2.4'
}
$switches += @('VICTORY_MOUSE_CAPTURE=1','VICTORY_MOUSE_WARP=1','VICTORY_FULLSCREEN=1')
$options = @('play',$game,'--dlss',$dlss,'--fg-type','dlss','--framegen','6')
if ($native) { $options += '--series-s' } else { $options += @('--res','1440') }
foreach ($setting in $switches) { $options += @('--set',$setting) }
if ($SelectPlayerA) { $options += @('--set','VICTORY_KEYS=22-22.7:Enter') }
if ($TraceInput) { $options += @('--set','VICTORY_LOG=warn,victory_hle::modules::gameinput=trace') }
$menu = Join-Path $root 'localappdata/victory/victory-settings.txt'
# A private fixed preset owns these choices. The upstream loader reads MENU_S_RES before CLI DLSS.
$menuText = (@("VICTORY_MENU_CONSOLE=$console","VICTORY_MENU_DLSS=$dlss","VICTORY_MENU_S_RES=$sPicture",'VICTORY_MENU_RES=1440','VICTORY_MENU_FG_TYPE=dlss','VICTORY_MENU_FRAMEGEN=6','VICTORY_MENU_FPS=1000') + $switches) -join "`r`n"
$menuText += "`r`n"
if ($CheckOnly) {
    if ((Get-FileHash -LiteralPath $game).Hash -ne 'E95020B2FA4A721DB3DF59FDECF75621730AC559D8835252F6C3B658D5A08993') {throw 'Game hash differs from the benchmark.'}
    if ($dock) {
        foreach ($relative in @('data','cache')) {
            $entries = Get-ChildItem -LiteralPath (Join-Path $root $relative) -Recurse -Force
            if ($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) { throw "Redirected file or folder inside $relative." }
        }
    }
    [pscustomobject]@{Mode=$profile.Mode; Renderer=$exe; Game=$game; SDK=$sdk; Data=(Join-Path $root 'data'); Cache=(Join-Path $root 'cache'); Menu=$menu; Logs=(Join-Path $root 'localappdata/victory/logs'); MenuOnLaunch=$menuText; Arguments=$options; Nickname='nandomneto'; MouseBridge=(!$NativeMouseOnly); MouseScript=$mouseScript; ClientLibrary=$clientLibrary; ClientSHA256=$clientSha256}
    return
}
$mutex = [Threading.Mutex]::new($false,'Local\VIctoryNvidiaCheckpointAB')
$held = $false
try {
    try { $held = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (!$held) {throw 'A VIctory session is already using the benchmark GPU.'}
    if (@(Get-Process -Name nandomneto -ErrorAction SilentlyContinue | Where-Object Path -eq $exe).Count) {throw 'This profile is already running.'}
    if (![IO.File]::Exists($menu) -or [IO.File]::ReadAllText($menu) -cne $menuText) {
        $tmp = $menu + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
        try {
            [IO.File]::WriteAllText($tmp,$menuText,[Text.UTF8Encoding]::new($false))
            if ([IO.File]::Exists($menu)) { [IO.File]::Replace($tmp,$menu,($tmp+'.bak')); [IO.File]::Delete($tmp+'.bak') } else { [IO.File]::Move($tmp,$menu) }
        } finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
    }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $exe
    $start.WorkingDirectory = $runtime
    $start.UseShellExecute = $false
    $options[1] = '"' + $game + '"'
    $start.Arguments = $options -join ' '
    foreach ($key in @($start.EnvironmentVariables.Keys | Where-Object { $_ -like 'VICTORY_*' })) { $start.EnvironmentVariables.Remove($key) }
    $start.EnvironmentVariables['LOCALAPPDATA'] = Join-Path $root 'localappdata'
    $start.EnvironmentVariables['VICTORY_DATA_DIR'] = Join-Path $root 'data'
    $start.EnvironmentVariables['VICTORY_CACHE_DIR'] = Join-Path $root 'cache'
    $start.EnvironmentVariables['VICTORY_GAME_DIR'] = Split-Path $game
    $start.EnvironmentVariables['VICTORY_STREAMLINE_DIR'] = $sdk
    $mouseProcess = $null
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (!$NativeMouseOnly) {
            $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
            if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                Write-Warning 'The gamepad mouse helper requires a normal user session. Start the launcher without Run as administrator to use it.'
            } else {
                $windowsPowerShell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
                if (![Environment]::Is64BitProcess) { $windowsPowerShell = Join-Path $env:SystemRoot 'Sysnative/WindowsPowerShell/v1.0/powershell.exe' }
                $logPrefix = Join-Path $root ('localappdata/victory/logs/mouse-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $process.Id)
                $mouseArgs = @('-NoLogo','-NoProfile','-NonInteractive','-File',('"' + $mouseScript + '"'),
                    '-GameProcessId',$process.Id,'-GameExecutable',('"' + $exe + '"'),
                    '-ClientLibrary',('"' + $clientLibrary + '"'),'-ClientSha256',$clientSha256)
                try {
                    $mouseProcess = Start-Process -FilePath $windowsPowerShell -ArgumentList $mouseArgs -WorkingDirectory $root -WindowStyle Hidden -PassThru -RedirectStandardOutput ($logPrefix + '.log') -RedirectStandardError ($logPrefix + '.err')
                } catch { Write-Warning ("Could not start mouse look. " + $_.Exception.Message) }
            }
        }
        try { & $nickname -GameProcess $process -Nickname 'nandomneto' } catch { Write-Warning $_.Exception.Message }
        $process.WaitForExit()
        $result = $process.ExitCode
    } finally {
        if ($mouseProcess) {
            try {
                if ($process.HasExited -and !$mouseProcess.WaitForExit(2000)) {
                    $stopEvent = $null
                    if ([Threading.EventWaitHandle]::TryOpenExisting(('Local\VIctoryMouseCameraStop-' + $process.Id), [ref]$stopEvent)) {
                        try { [void]$stopEvent.Set() } finally { $stopEvent.Dispose() }
                    }
                    if (!$mouseProcess.WaitForExit(4000)) { $mouseProcess.Kill(); [void]$mouseProcess.WaitForExit(1500) }
                }
            } catch [InvalidOperationException] { }
            finally { $mouseProcess.Dispose() }
        }
        $process.Dispose()
    }
} finally { if ($held) {$mutex.ReleaseMutex()}; $mutex.Dispose() }
exit $result
