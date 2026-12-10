# run-join.ps1 [-Keep] [-Dry] [-ClientZip PATH] : the joined test on WINDOWS (1.7.1, 2026-12-10). Shape copied from Njord's run-mp.ps1.
#
# A throwaway dedicated server (port 2650, not public, its own save folder) runs THIS build of TortalPortal, and the real Valheim client
# (windowed 1280 x 720) joins it twice with the RELEASED 1.7.0 package, as every player has it. Smoothbrain's Guilds is on both sides.
# Checks: src/Join.cs. Between the two sessions the server is stopped WITH A SAVE and started again.
#
# What it never touches: the Steam install (both games are MIRRORED), any mod-manager profile (Guilds.dll is only READ from one), any real
# save, the registry (exported before, put back after, compared) and the real game data (hashed before and after).
#
# ALWAYS through the gate, from the mod folder (a server AND a client: one heavy job). It takes the screen for about 10 minutes:
#     powershell -NoProfile -ExecutionPolicy Bypass -File $env:USERPROFILE\valheim-testbed\heavy.ps1 12G tortal-join powershell -NoProfile -ExecutionPolicy Bypass -File tools\tortal-autotest\run-join.ps1
# Results: %USERPROFILE%\valheim-testbed\autotest-tortal-mp\runs\<stamp>\ . Exit 0 PASS, 1 FAIL, 2 setup error, 3 not safe to start, 4 NOT ASSESSED.
param([switch]$Keep, [switch]$Dry, [string]$ClientZip = "")
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = (Resolve-Path "$Mod\..\libs-Tools").Path
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamRoot = "C:\Program Files (x86)\Steam"
$SteamClient = "$SteamRoot\steamapps\common\Valheim"
$SteamServer = "$SteamRoot\steamapps\common\Valheim dedicated server"
$TB = "$env:USERPROFILE\valheim-testbed"
$Base = "$TB\autotest-tortal-mp"
$ClientGame = "$TB\autotest-tortal\client-game"
$ServerGame = "$Base\server-game"
$Pack = "$Base\pack"
$ModDll = "$Mod\bin\Release\net48\TortalPortal.dll"
if (-not $ClientZip) { $ClientZip = "$Base\TortalPortal-v1.7.0-hexium.zip" }   # kept beside the runs: a fold deletes the older zip from HexiumDist
$GuildsDll = "$env:APPDATA\com.kesomannen.gale\valheim\profiles\Blood Fury - EndUser\BepInEx\plugins\Smoothbrain-Guilds\Guilds.dll"
$DriverDll = "$Here\bin\TortalAutoTest.dll"
$Port = 2650; $Password = "tpjoin2650"   # throwaway local test server only, not public
$Version = ([xml](Get-Content "$Mod\TortalPortal.csproj" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$Ts = Get-Date -Format yyyyMMdd-HHmmss
$W = "$Base\runs\$Ts"

function Log($text) { $line = "[mp $(Get-Date -Format HH:mm:ss)] $text"; Write-Output $line; Add-Content "$W\rig.log" $line -Encoding utf8 }

# ---- preflight (nothing changes before these pass) ------------------------------------------------------------------------------------------------
foreach ($f in @($ModDll, $ClientZip, $GuildsDll, $DriverDll, $BepZip, "$SteamServer\valheim_server.exe", "$SteamClient\valheim.exe")) { if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 } }
$newer = @(Get-ChildItem $Mod -Recurse -Include *.cs, *.json -File | Where-Object { $_.FullName -notmatch '\\(tools|bin|obj|HexiumDist|screenshots|\.git|\.idea)\\' -and $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
if ($newer.Count -gt 0) { Write-Output "the mod source is newer than $ModDll ($($newer[0].Name)): rebuild first"; exit 2 }
$newerDrv = @(Get-ChildItem "$Here\src" -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime })
if ($newerDrv.Count -gt 0) { Write-Output "the driver source is newer than $DriverDll ($($newerDrv[0].Name)): rebuild first"; exit 2 }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "REFUSING: Steam is not running"; exit 3 }
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
if ($used -contains $Port -or $used -contains ($Port + 1)) { Write-Output "REFUSING: UDP $Port or $($Port + 1) is in use"; exit 3 }
$freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
if ($freeMb -lt 9000) { Write-Output "REFUSING: only $freeMb MB of RAM free (a server and a client need about 6 GB, plus the desktop)"; exit 3 }
Write-Output "server TortalPortal $Version (sha256 $((Get-FileHash $ModDll).Hash.Substring(0,12))), client package $(Split-Path $ClientZip -Leaf) (sha256 $((Get-FileHash $ClientZip).Hash.Substring(0,12))), driver $((Get-FileHash $DriverDll).Hash.Substring(0,12)), port $Port, $freeMb MB free"
if ($Dry) { exit 0 }

New-Item -ItemType Directory -Force $W, "$W\saves", "$W\client-saves", "$W\server-out", "$W\client-1", "$W\client-2" | Out-Null
Log "run $Ts"

# ---- private game copies, BepInEx, the mod --------------------------------------------------------------------------------------------------------
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
function Install-Profile($game, $isClient) {
    Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $game -Force
    if (Test-Path "$game\BepInEx") { Remove-Item "$game\BepInEx" -Recurse -Force }
    New-Item -ItemType Directory -Force "$game\BepInEx\config", "$game\BepInEx\plugins\Wubarrk-TortalPortal", "$game\BepInEx\plugins\Smoothbrain-Guilds", "$game\BepInEx\plugins\TortalAutoTest" | Out-Null
    Copy-Item "$bp\BepInEx\core" "$game\BepInEx\" -Recurse -Force
    Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$game\BepInEx\config\" -Force
    if ($isClient) { Expand-Archive $ClientZip "$W\client-pkg" -Force; Copy-Item "$W\client-pkg\plugins\*" "$game\BepInEx\plugins\Wubarrk-TortalPortal\" -Recurse -Force }
    else { Copy-Item $ModDll "$game\BepInEx\plugins\Wubarrk-TortalPortal\" -Force }
    Copy-Item $GuildsDll "$game\BepInEx\plugins\Smoothbrain-Guilds\" -Force
    Copy-Item $DriverDll "$game\BepInEx\plugins\TortalAutoTest\" -Force
}
foreach ($pair in @(@($SteamClient, $ClientGame), @($SteamServer, $ServerGame))) {
    Log "mirroring $($pair[0]) into $($pair[1]) (first time: a few GB; afterwards only what changed)"
    robocopy $pair[0] $pair[1] /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Log "copying failed (robocopy $LASTEXITCODE)"; exit 2 }
    Install-Profile $pair[1] ($pair[1] -eq $ClientGame)
}
Get-ChildItem "$ClientGame\BepInEx\plugins", "$ServerGame\BepInEx\plugins" -Recurse -Filter *.dll | Get-FileHash | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content "$W\dll.sha256"

# The throwaway server's admin list: one made-up id (Join.cs AdminHost), so the real client is NOT an admin until the test makes it one.
Set-Content "$W\saves\adminlist.txt" "76561190000000002" -Encoding ascii

# ---- safety baseline: the real game data and the registry -----------------------------------------------------------------------------------------
$RealData = @("$env:USERPROFILE\AppData\LocalLow\IronGate") + @(Get-ChildItem "$SteamRoot\userdata" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\892970" } | Where-Object { Test-Path $_ })
function Hash-Real { $rows = foreach ($d in $RealData) { if (Test-Path $d) { Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "$((Get-FileHash $_.FullName -ErrorAction SilentlyContinue).Hash)  $($_.FullName)" } } }; @($rows | Sort-Object) }
$realBefore = Hash-Real
$realBefore | Set-Content "$W\real-data-before.txt"
$RegKey = "HKCU\Software\IronGate"
$hadReg = $false
cmd /c "reg query `"$RegKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$RegKey`" `"$W\registry-before.reg`" /y >nul 2>&1"; $hadReg = $true }
Log "safety baseline: $($realBefore.Count) real game-data file(s) hashed; registry $RegKey $(if ($hadReg) { 'exported' } else { 'absent' })"

# ---- server and client ----------------------------------------------------------------------------------------------------------------------------
$Console = "$W\server-console.log"
$script:server = $null
$script:client = $null
$MpVars = "SteamAppId", "TP_AUTOTEST_OUT", "TP_AUTOTEST_TIMEOUT", "TP_AUTOTEST_SAVEDIR", "TP_MP_ROLE", "TP_MP_TARGET", "TP_MP_PASSWORD", "TP_MP_SESSION", "TP_MP_STATE"
function Clear-MpEnv { foreach ($v in $MpVars) { Remove-Item "Env:\$v" -ErrorAction SilentlyContinue } }

function Start-Server($label) {
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:TP_AUTOTEST_OUT = "$W\server-out"; $env:TP_MP_ROLE = "server"; $env:TP_AUTOTEST_TIMEOUT = "3000"
    # Each start logs to its own file (Unity truncates -logFile); once it is up, it is appended to server-console.log.
    $logFile = "$W\server-console-$(Get-Date -Format HHmmss).log"
    $script:server = Start-Process "$ServerGame\valheim_server.exe" -WorkingDirectory $ServerGame -PassThru -WindowStyle Hidden -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ServerGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-nographics", "-batchmode", "-name", "TortalJoin", "-port", "$Port", "-world", "TortalJoin", "-password", $Password,
        "-public", "0", "-savedir", "`"$W\saves`"", "-saveinterval", "1800", "-logFile", "`"$logFile`"")
    Clear-MpEnv
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 400) {
        Start-Sleep -Seconds 2
        if (Select-String -Path $logFile -Pattern "Opened Steam server" -Quiet -ErrorAction SilentlyContinue) {
            Get-Content $logFile | Add-Content $Console
            Start-Sleep -Seconds 5
            Log "server up ($label), pid $($script:server.Id), after $([int]((Get-Date) - $t0).TotalSeconds) s"
            return $true
        }
    }
    Log "server ($label) did not open for joins; see $logFile"
    return $false
}

function Stop-Server {
    if (-not $script:server -or $script:server.HasExited) { return }
    Remove-Item "$W\server-out\stop-saved.txt" -ErrorAction SilentlyContinue
    Set-Content "$W\server-out\stop-request.txt" "stop" -Encoding ascii
    Log "asked the server to save and quit (stop-request.txt)"
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 90) { Start-Sleep -Seconds 1 }
    $saved = if (Test-Path "$W\server-out\stop-saved.txt") { (Get-Content "$W\server-out\stop-saved.txt" -Raw).Trim() } else { "no stop-saved.txt" }
    if (-not $script:server.HasExited) { Log "server did not quit in 90 s ($saved): killing it"; Stop-Process -Id $script:server.Id -Force; Start-Sleep -Seconds 5 }
    else { Log "server quit: $saved" }
    Copy-Item "$ServerGame\BepInEx\LogOutput.log" "$W\server-out\LogOutput-$(Get-Date -Format HHmmss).log" -ErrorAction SilentlyContinue
}

function Run-Client($session) {
    $O = "$W\client-$session"
    Remove-Item "$O\done.txt" -ErrorAction SilentlyContinue
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:TP_AUTOTEST_OUT = $O; $env:TP_AUTOTEST_TIMEOUT = "900"; $env:TP_AUTOTEST_SAVEDIR = "$W\client-saves"
    $env:TP_MP_TARGET = "127.0.0.1:$Port"; $env:TP_MP_PASSWORD = $Password; $env:TP_MP_SESSION = "$session"; $env:TP_MP_STATE = $W
    $script:client = Start-Process "$ClientGame\valheim.exe" -WorkingDirectory $ClientGame -PassThru -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ClientGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-logFile", "`"$O\Player.log`"")
    Clear-MpEnv
    Log "client session $session (pid $($script:client.Id); a Valheim window opens)"
    $t0 = Get-Date; $doneAt = $null
    while (-not $script:client.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 1100) {
        if (-not $doneAt -and (Test-Path "$O\done.txt")) { $doneAt = Get-Date }
        if ($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 120) { break }
        Start-Sleep -Seconds 2
    }
    if (-not $script:client.HasExited) {
        Log "client $session still up: stopping it"
        $script:client.CloseMainWindow() | Out-Null
        if (-not $script:client.WaitForExit(20000)) { $script:client.Kill(); $script:client.WaitForExit(10000) | Out-Null }
    }
    $script:client = $null
    for ($i = 0; $i -lt 6 -and @(Get-Process valheim -ErrorAction SilentlyContinue).Count -gt 0; $i++) { Start-Sleep -Seconds 5 }
    Copy-Item "$ClientGame\BepInEx\LogOutput.log" "$O\" -ErrorAction SilentlyContinue
    $first = if (Test-Path "$O\results.txt") { (Get-Content "$O\results.txt" -TotalCount 1) } else { "no results" }
    Log "    $first"
}

$ranToEnd = $false
try {
    if (-not (Start-Server "first start")) { throw "server did not start" }
    Run-Client 1
    Start-Sleep -Seconds 5
    Stop-Server
    if (-not (Start-Server "after the restart")) { throw "server did not restart" }
    Run-Client 2
    Stop-Server
    $ranToEnd = $true
}
catch { Log "stopped early: $($_.Exception.Message)" }
finally {
    $ErrorActionPreference = "Continue"
    if ($script:client -and -not $script:client.HasExited) { $script:client.Kill() }
    if ($script:server -and -not $script:server.HasExited) { Stop-Server }
    Clear-MpEnv
    if ($hadReg) {
        cmd /c "reg export `"$RegKey`" `"$W\registry-after-run.reg`" /y >nul 2>&1"
        cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"
        cmd /c "reg import `"$W\registry-before.reg`" >nul 2>&1"
        cmd /c "reg export `"$RegKey`" `"$W\registry-restored.reg`" /y >nul 2>&1"
        $regOk = -not (Compare-Object (Get-Content "$W\registry-before.reg") (Get-Content "$W\registry-restored.reg"))
    } else {
        cmd /c "reg query `"$RegKey`" >nul 2>&1"; if ($LASTEXITCODE -eq 0) { cmd /c "reg delete `"$RegKey`" /f >nul 2>&1" }
        $regOk = $true
    }
    $realAfter = Hash-Real
    $realAfter | Set-Content "$W\real-data-after.txt"
    $realDiff = @(Compare-Object $realBefore $realAfter | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
}

# ---- the verdict: FAIL > NOT ASSESSED > PASS, with the denominator ---------------------------------------------------------------------------------
$Res = "$W\results.txt"
$rows = foreach ($s in "server-out", "client-1", "client-2") {
    if (Test-Path "$W\$s\results.txt") { Get-Content "$W\$s\results.txt" -Encoding utf8 | Where-Object { $_ -match '^(PASS|FAIL|INFO|WARN)' } | ForEach-Object { "[$s] $_" } }
}
$rows += "[rig] $(if ($regOk) { 'PASS' } else { 'FAIL' })  the game's registry settings ($RegKey) are exactly as before"
$rows += "[rig] $(if ($realDiff.Count -eq 0) { 'PASS' } else { 'FAIL' })  the real game data ($($realBefore.Count) file(s)) is byte-identical before and after$(if ($realDiff.Count) { ': SAFETY VIOLATION ' + (($realDiff | Select-Object -First 3) -join ' | ') })"
$rows | Set-Content $Res -Encoding utf8
$nPass = @($rows | Where-Object { $_ -match '\] PASS' }).Count
$nFail = @($rows | Where-Object { $_ -match '\] FAIL' }).Count
$why = ""
function Has($file, $text) { (Test-Path $file) -and (Select-String -Path $file -SimpleMatch $text -Quiet) }
if (-not $ranToEnd) { $why = "the run stopped early (see rig.log)" }
elseif (-not (Has "$W\client-1\results.txt" "session 1 finished")) { $why = "session 1 never reached its end" }
elseif (-not (Has "$W\client-2\results.txt" "session 2 finished")) { $why = "session 2 never reached its end" }
$nErr = 0
foreach ($f in @(Get-ChildItem "$W\client-*\LogOutput.log", "$W\server-out\LogOutput-*.log" -ErrorAction SilentlyContinue)) {
    $hits = @(Select-String -Path $f.FullName -Pattern '\[(Error|Fatal)|Exception' | Where-Object { $_.Line -notmatch 'RESULT|TortalAutoTest|TortalPortal AutoTest' -and $_.Line -match 'TortalPortal' })
    $nErr += $hits.Count
    $hits | Select-Object -First 5 | ForEach-Object { "    $($f.Directory.Name)\$($f.Name): $($_.Line)" }
}
Get-Content $Res -Encoding utf8
$v = if ($nFail -gt 0 -or $nErr -gt 0) { "FAIL" } elseif ($why) { "NOT ASSESSED" } else { "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $v  ($nPass pass, $nFail fail of $($nPass + $nFail) checks; $nErr TortalPortal error lines across the client and server logs)"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "all output: $W"
Add-Content $Res "VERDICT: $v" -Encoding utf8
if (-not $Keep) { Remove-Item "$W\client-saves" -Recurse -Force -ErrorAction SilentlyContinue }
exit $(switch ($v) { "PASS" { 0 } "FAIL" { 1 } default { 4 } })
