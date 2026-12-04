# run-autotest.ps1 [-Only LETTERS] [-Timeout SEC] [-ModDll PATH] [-Zip PATH] [-Keep] [-Dry]
#
# TortalPortal's unattended in-game test on WINDOWS (the Linux original is run-autotest.sh; same driver, same results.tsv).
# Ported 2026-12-04 from Sailwright's tools/sailwright-autotest/run-autotest.ps1 for TortalPortal 1.7.0 (menus v2 + 9L).
# The real Valheim client, WINDOWED 1280 x 720, single-player world, BepInEx 5.4.2360 + TortalPortal + the TortalAutoTest driver.
# Phases: A boot, W world, U menus schema v2, L 9L languages, D/G/S/Z the corpse run and grave ward (-Only letters).
#
# IT IS ONE HEAVY JOB (a game client): one at a time on this machine, through heavy.ps1, from the mod folder:
#     & "$env:USERPROFILE\valheim-testbed\heavy.ps1" 6G tortal-client powershell -File tools\tortal-autotest\run-autotest.ps1
#
# What it never touches:
#   - the Steam install: the client is MIRRORED to %USERPROFILE%\valheim-testbed\autotest-tortal\client-game, and BepInEx (winhttp.dll) goes only there;
#   - any Gale profile, any real save: the driver sends every character and world to <run>\saves (Utils.SetSaveDataPath) and refuses to run otherwise;
#   - the game's settings in the registry (HKCU\Software\IronGate): exported before and put back after, then compared (phase L switches
#     languages, phase U resizes the window);
#   - checked independently: every file under AppData\LocalLow\IronGate and Steam's userdata\*\892970 is hashed before and after.
#
# Exit: 0 PASS, 1 FAIL, 2 setup error (nothing run), 3 not safe to start, 4 NOT ASSESSED (did not finish, or checks skipped).
param([string]$Only = "", [int]$Timeout = 1800, [string]$ModDll = "", [string]$Zip = "", [switch]$Keep, [switch]$Dry)
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = (Resolve-Path "$Mod\..\libs-Tools").Path
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamClient = "C:\Program Files (x86)\Steam\steamapps\common\Valheim"
$Base = "$env:USERPROFILE\valheim-testbed\autotest-tortal"
$ClientGame = "$Base\client-game"
$Pack = "$Base\pack"
if (-not $ModDll) { $ModDll = "$Mod\bin\Release\net48\TortalPortal.dll" }
$DriverDll = "$Here\bin\TortalAutoTest.dll"
$Version = ([xml](Get-Content "$Mod\TortalPortal.csproj" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$Ts = Get-Date -Format yyyyMMdd-HHmmss
$Run = "$Base\runs\$Ts"
$Results = "$Run\results-rig.txt"

function Log($text) { $line = "[rig $(Get-Date -Format HH:mm:ss)] $text"; Write-Output $line; Add-Content "$Run\rig.log" $line -Encoding utf8 }
function Check($id, $what, [bool]$ok, $why = "") {
    $line = if ($ok) { "PASS`trig`t$id $what`t" } else { "FAIL`trig`t$id $what`t$why" }
    Write-Output ($line -replace "`t", "  "); Add-Content $Results $line -Encoding utf8
}

# ---- preflight (nothing changes before these pass) ------------------------------------------------------------------------------------------------
$need = @($BepZip, "$SteamClient\valheim.exe", $DriverDll)
if ($Zip) { $need += $Zip } else { $need += $ModDll }
foreach ($f in $need) { if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 } }
if (-not $Zip) {
    $newer = @(Get-ChildItem $Mod -Recurse -Include *.cs, *.json -File | Where-Object { $_.FullName -notmatch '\\(tools|bin|obj|HexiumDist|\.git|\.idea)\\' -and $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
    if ($newer.Count -gt 0) { Write-Output "the mod source is newer than $ModDll ($($newer[0].Name)): rebuild first"; exit 2 }
}
$newerDrv = @(Get-ChildItem "$Here\src" -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime })
if ($newerDrv.Count -gt 0) { Write-Output "the driver source is newer than $DriverDll ($($newerDrv[0].Name)): rebuild first"; exit 2 }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "REFUSING: Steam is not running (the game cannot start SteamAPI without it)"; exit 3 }
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
$freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
if ($freeMb -lt 6000) { Write-Output "REFUSING: only $freeMb MB of RAM free (the client needs about 3 GB, plus room for the desktop)"; exit 3 }
$modShown = if ($Zip) { "package $Zip" } else { $ModDll }
Write-Output "TortalPortal $Version ($modShown, sha256 $((Get-FileHash $(if ($Zip) { $Zip } else { $ModDll })).Hash.Substring(0,12))), driver $((Get-FileHash $DriverDll).Hash.Substring(0,12)), phases $(if ($Only) { "A W $Only" } else { 'all' }), timeout ${Timeout}s, $freeMb MB free"
if ($Dry) { exit 0 }

New-Item -ItemType Directory -Force $Run, "$Run\saves" | Out-Null
New-Item -ItemType File -Force $Results | Out-Null
Log "run $Ts"

# ---- private game copy, BepInEx, the mod ----------------------------------------------------------------------------------------------------------
Log "mirroring the client into $ClientGame (first time: a few GB; afterwards only what changed)"
robocopy $SteamClient $ClientGame /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Log "copying the client failed (robocopy $LASTEXITCODE)"; exit 2 }
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $ClientGame -Force
if (Test-Path "$ClientGame\BepInEx") { Remove-Item "$ClientGame\BepInEx" -Recurse -Force }
New-Item -ItemType Directory -Force "$ClientGame\BepInEx\config", "$ClientGame\BepInEx\plugins\Wubarrk-TortalPortal", "$ClientGame\BepInEx\plugins\TortalAutoTest" | Out-Null
Copy-Item "$bp\BepInEx\core" "$ClientGame\BepInEx\" -Recurse -Force
Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$ClientGame\BepInEx\config\" -Force
if ($Zip) {
    Expand-Archive $Zip "$Run\pkg" -Force
    Copy-Item "$Run\pkg\plugins\*" "$ClientGame\BepInEx\plugins\Wubarrk-TortalPortal\" -Recurse -Force
} else { Copy-Item $ModDll "$ClientGame\BepInEx\plugins\Wubarrk-TortalPortal\" -Force }
Copy-Item $DriverDll "$ClientGame\BepInEx\plugins\TortalAutoTest\" -Force
# 9L (phase L): a player's override folder that adds a language (one real key, one unknown), and a broken file that must be skipped
$Tr = "$ClientGame\BepInEx\config\TortalPortal\Translations"
New-Item -ItemType Directory -Force "$Tr\Swedish", "$Tr\French" | Out-Null
Set-Content "$Tr\Swedish\test.json" '{ "tortal_ui_cancel": "Avbryt", "tortal_not_a_key": "x" }' -Encoding ascii
Set-Content "$Tr\French\broken.json" '{ "tortal_ui_cancel": ' -Encoding ascii
Get-ChildItem "$ClientGame\BepInEx\plugins" -Recurse -Filter *.dll | Get-FileHash | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content "$Run\dll.sha256"

# ---- safety baseline: the real game data and the registry -----------------------------------------------------------------------------------------
$RealData = @("$env:USERPROFILE\AppData\LocalLow\IronGate") + @(Get-ChildItem "C:\Program Files (x86)\Steam\userdata" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\892970" } | Where-Object { Test-Path $_ })
function Hash-Real { $rows = foreach ($d in $RealData) { if (Test-Path $d) { Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "$((Get-FileHash $_.FullName -ErrorAction SilentlyContinue).Hash)  $($_.FullName)" } } }; @($rows | Sort-Object) }
$realBefore = Hash-Real
$realBefore | Set-Content "$Run\real-data-before.txt"
$RegKey = "HKCU\Software\IronGate"
$hadReg = $false
cmd /c "reg query `"$RegKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$RegKey`" `"$Run\registry-before.reg`" /y >nul 2>&1"; $hadReg = $true }
Log "safety baseline: $($realBefore.Count) real game-data file(s) hashed in $($RealData.Count) folder(s); registry $RegKey $(if ($hadReg) { 'exported' } else { 'absent' })"

# ---- the run --------------------------------------------------------------------------------------------------------------------------------------
$client = $null; $finished = $false
try {
    $env:SteamAppId = "892970"
    $env:TP_AUTOTEST_OUT = $Run
    $env:TP_AUTOTEST_TIMEOUT = "$Timeout"
    $env:TP_AUTOTEST_ONLY = $Only
    $env:TP_AUTOTEST_SAVEDIR = "$Run\saves"
    $env:TP_AUTOTEST_TRANSLATIONS = "$Mod\Translations"
    $cliArgs = @("--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ClientGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-logFile", "`"$Run\Player.log`"")
    $client = Start-Process "$ClientGame\valheim.exe" -ArgumentList $cliArgs -WorkingDirectory $ClientGame -PassThru
    Log "started the client (pid $($client.Id)); waiting for $Run\done.txt (up to $($Timeout + 180) s)"
    $t0 = Get-Date
    $doneAt = $null
    while (-not $client.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt ($Timeout + 180)) {
        if (-not $doneAt -and (Test-Path "$Run\done.txt")) { $doneAt = Get-Date; $finished = $true; Log "results written after $([int]((Get-Date) - $t0).TotalSeconds) s; letting the game log out and quit" }
        if ($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 120) { Log "the game did not quit 120 s after its results: stopping it"; break }
        Start-Sleep -Seconds 2
    }
    if (-not $finished -and (Test-Path "$Run\done.txt")) { $finished = $true }
    if (-not $client.HasExited) {
        if (-not $doneAt) { Log "no results after $($Timeout + 180) s: stopping the game" }
        $client.CloseMainWindow() | Out-Null
        if (-not $client.WaitForExit(20000)) { $client.Kill(); $client.WaitForExit(10000) | Out-Null }
    }
    Log "the client exited"
}
finally {
    $ErrorActionPreference = "Continue"
    if ($client -and -not $client.HasExited) { $client.Kill() }
    foreach ($v in "SteamAppId", "TP_AUTOTEST_OUT", "TP_AUTOTEST_TIMEOUT", "TP_AUTOTEST_ONLY", "TP_AUTOTEST_SAVEDIR", "TP_AUTOTEST_TRANSLATIONS") { Remove-Item "Env:\$v" -ErrorAction SilentlyContinue }
    Copy-Item "$ClientGame\BepInEx\LogOutput.log" "$Run\LogOutput.log" -ErrorAction SilentlyContinue
    if ($hadReg) {
        cmd /c "reg export `"$RegKey`" `"$Run\registry-after-run.reg`" /y >nul 2>&1"
        $changed = [bool](Compare-Object (Get-Content "$Run\registry-before.reg") (Get-Content "$Run\registry-after-run.reg" -ErrorAction SilentlyContinue))
        cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"
        cmd /c "reg import `"$Run\registry-before.reg`" >nul 2>&1"
        cmd /c "reg export `"$RegKey`" `"$Run\registry-restored.reg`" /y >nul 2>&1"
        $same = -not (Compare-Object (Get-Content "$Run\registry-before.reg") (Get-Content "$Run\registry-restored.reg"))
        Check "R92-registry" "the game's registry settings ($RegKey) are exactly as before ($(if ($changed) { 'the run wrote to them; put back from the export' } else { 'untouched' }))" $same "the restored export differs; see $Run\registry-*.reg"
    } else {
        $exists = $false; cmd /c "reg query `"$RegKey`" >nul 2>&1"; if ($LASTEXITCODE -eq 0) { $exists = $true; cmd /c "reg export `"$RegKey`" `"$Run\registry-created.reg`" /y >nul 2>&1"; cmd /c "reg delete `"$RegKey`" /f >nul 2>&1" }
        Check "R92-registry" "the game's registry settings ($RegKey) did not exist before and do not now$(if ($exists) { ' (the run created them; removed)' })" $true
    }
    $realAfter = Hash-Real
    $realAfter | Set-Content "$Run\real-data-after.txt"
    $diff = @(Compare-Object $realBefore $realAfter | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
    Check "R90-real-data" "the real game data ($($realBefore.Count) file(s) under AppData\LocalLow\IronGate and Steam Cloud's 892970) is byte-identical before and after" ($diff.Count -eq 0) ("SAFETY VIOLATION: " + (($diff | Select-Object -First 5) -join " | "))
}

# ---- report ---------------------------------------------------------------------------------------------------------------------------------------
$errs = @(Select-String -Path "$Run\LogOutput.log" -Pattern "\[(Error|Fatal)|Exception|Feature Lost" -ErrorAction SilentlyContinue | Where-Object { $_.Line -notmatch "RESULT" } | ForEach-Object { $_.Line })
if (-not $Keep) { Remove-Item "$Run\saves" -Recurse -Force -ErrorAction SilentlyContinue }
$rows = @()
if (Test-Path "$Run\results.tsv") { $rows += @(Get-Content "$Run\results.tsv" -Encoding utf8 | Select-Object -Skip 1) }
$rows += @(Get-Content $Results -Encoding utf8)
$p = @($rows | Where-Object { $_ -match "^PASS`t" }).Count
$f = @($rows | Where-Object { $_ -match "^FAIL`t" }).Count
$s = @($rows | Where-Object { $_ -match "^SKIP`t" -and $_ -notmatch "not selected" }).Count
$na = @($rows | Where-Object { $_ -match "^NOTA`t" }).Count
$why = ""
if (-not $finished) { $why = "no done.txt: the run never finished" }
elseif ((Get-Content "$Run\done.txt" -Raw) -match "overall timeout|safety refusal") { $why = (Get-Content "$Run\done.txt" -Raw).Trim() }
elseif ($p + $f -eq 0) { $why = "0 checks reported a result" }
elseif ($s -gt 0) { $why = "$s check(s) were skipped" }
elseif ($na -gt 0) { $why = "$na check(s) not assessed (NOTA lines)" }
Write-Output ""
Write-Output "==== results ($Run\results.txt)"
if (Test-Path "$Run\results.txt") { Get-Content "$Run\results.txt" -Encoding utf8 }
Get-Content $Results -Encoding utf8 | ForEach-Object { $_ -replace "`t", "  " }
Write-Output ""
Write-Output "==== $($errs.Count) error line(s) in LogOutput.log"
$errs | Select-Object -First 30
$verdict = if ($f -gt 0) { "FAIL" } elseif ($why) { "NOT ASSESSED" } else { "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $verdict  ($p pass, $f fail, $s skipped, $na not assessed of $($p + $f + $s + $na) checks; $($errs.Count) error lines)"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "screenshots: $Run\img"
Write-Output "all output: $Run"
Add-Content "$Run\results.txt" "VERDICT: $verdict" -Encoding utf8
exit $(if ($f -gt 0) { 1 } elseif ($why) { 4 } else { 0 })
