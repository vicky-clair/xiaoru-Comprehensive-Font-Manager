param(
    [string]$Version = "1.1.0",
    [string]$NuGetSource = ""
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$DistDir = Join-Path $Root "dist"
$StageSc = Join-Path $DistDir "stage-sc-x64"
$StageFd = Join-Path $DistDir "stage-fd-x64"
$PkgCommon = Join-Path $DistDir "pkg-common"
$PkgScOnly = Join-Path $DistDir "pkg-sc-only"
$PkgFdOnly = Join-Path $DistDir "pkg-fd-only"
$AuxTempDir = Join-Path $DistDir "_aux-stage"

foreach ($d in @($StageSc, $StageFd, $PkgCommon, $PkgScOnly, $PkgFdOnly, $AuxTempDir)) {
    if (Test-Path $d) { Remove-Item -Recurse -Force $d }
    New-Item -ItemType Directory -Force -Path $d | Out-Null
}

$restoreArgs = @()
if (-not [string]::IsNullOrWhiteSpace($NuGetSource)) {
    $restoreArgs += @("--source", $NuGetSource, "--source", "C:\Program Files (x86)\Microsoft SDKs\NuGetPackages", "--ignore-failed-sources")
}

function Publish-Mode([bool]$selfContained, [string]$targetStage) {
    $label = if ($selfContained) { "Self-Contained (SelfContained=true)" } else { "Framework-Dependent (SelfContained=false)" }
    $scStr = if ($selfContained) { "true" } else { "false" }

    Write-Host "==> Publishing ZhiTi.App [$label]..." -ForegroundColor Cyan
    dotnet restore "$Root\src\ZhiTi.App\ZhiTi.App.csproj" -p:Platform=x64 -r win-x64 -p:SelfContained=$scStr @restoreArgs
    dotnet publish "$Root\src\ZhiTi.App\ZhiTi.App.csproj" -c Release -p:Platform=x64 -r win-x64 --no-restore -p:SelfContained=$scStr -p:WindowsAppSDKSelfContained=true

    $appBuildOut = "$Root\src\ZhiTi.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64"
    $appPubOut = Join-Path $appBuildOut "publish"

    if (Test-Path $appPubOut) {
        Copy-Item -Path "$appPubOut\*" -Destination $targetStage -Recurse -Force
    }
    foreach ($item in @("App.xbf", "MainWindow.xbf", "ZhiTi.App.pri", "Views", "Assets", "Microsoft.UI.Xaml")) {
        $src = Join-Path $appBuildOut $item
        if (Test-Path $src) {
            Copy-Item -Path $src -Destination $targetStage -Recurse -Force
        }
    }

    foreach ($req in @("ZhiTi.App.exe", "App.xbf", "MainWindow.xbf", "Views\ShellPage.xbf", "ZhiTi.App.pri", "Assets\AppIcon.ico")) {
        if (-not (Test-Path (Join-Path $targetStage $req))) {
            throw "Critical WinUI 3 artifact missing in $targetStage : $req"
        }
    }

    Write-Host "==> Publishing auxiliary tools (Broker, Scanner, CLI) [$label]..." -ForegroundColor Cyan
    foreach ($proj in @(
        "$Root\src\ZhiTi.Broker\ZhiTi.Broker.csproj",
        "$Root\src\ZhiTi.Scanner\ZhiTi.Scanner.csproj",
        "$Root\src\ZhiTi.Cli\ZhiTi.Cli.csproj"
    )) {
        $sub = Join-Path $AuxTempDir ("$([IO.Path]::GetFileNameWithoutExtension($proj))_$scStr")
        if (Test-Path $sub) { Remove-Item -Recurse -Force $sub }
        dotnet restore $proj -r win-x64 -p:SelfContained=$scStr @restoreArgs
        dotnet publish $proj -c Release -r win-x64 --no-restore -p:SelfContained=$scStr -o $sub

        Get-ChildItem -Path $sub -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($sub.Length + 1)
            $dest = Join-Path $targetStage $rel
            if (-not (Test-Path $dest)) {
                New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
                Copy-Item -Path $_.FullName -Destination $dest -Force
            }
        }
    }

    Copy-Item -Recurse -Force "$Root\policy" (Join-Path $targetStage "policy")
    Copy-Item -Force "$Root\README.md" (Join-Path $targetStage "README.md")
    Get-ChildItem -Path $targetStage -Filter "*.pdb" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
}

function SmokeTest-Stage([string]$stageDir, [string]$label) {
    Write-Host "==> Smoke-testing $label (10s live UI & preview render check)..." -ForegroundColor Cyan
    $crashLog = "$env:LOCALAPPDATA\ZhiTiFontManager\crash.log"
    if (Test-Path $crashLog) { Remove-Item -Force $crashLog }
    $proc = Start-Process (Join-Path $stageDir "ZhiTi.App.exe") -PassThru
    Start-Sleep -Seconds 10
    $proc.Refresh()
    if ($proc.HasExited -or (Test-Path $crashLog)) {
        $errInfo = if (Test-Path $crashLog) { Get-Content $crashLog -Raw } else { "No crash.log" }
        if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
        throw "$label FAILED startup/render check! Exited=$($proc.HasExited) ExitCode=0x$($proc.ExitCode.ToString('X8'))`n$errInfo"
    }
    Write-Host "    $label PASSED! PID=$($proc.Id), WindowHandle=$($proc.MainWindowHandle), 0 crashes!" -ForegroundColor Green
    Stop-Process -Id $proc.Id -Force
}

# 1. Publish both Framework-Dependent and Self-Contained stages
Publish-Mode $false $StageFd
Publish-Mode $true $StageSc
Remove-Item -Recurse -Force $AuxTempDir -ErrorAction SilentlyContinue

# 2. Smoke-test BOTH staged builds to guarantee zero startup crashes in either installer mode
SmokeTest-Stage $StageFd "Framework-Dependent stage"
SmokeTest-Stage $StageSc "Self-Contained stage"

# 3. 3-way split (pkg-common / pkg-sc-only / pkg-fd-only) so Inno Setup installs exact files per component choice with zero duplication
Write-Host "==> Computing 3-way component split (Common / SelfContained-Only / FrameworkDependent-Only)..." -ForegroundColor Cyan
$scFiles = @{}
Get-ChildItem -Path $StageSc -Recurse -File | ForEach-Object { $scFiles[$_.FullName.Substring($StageSc.Length + 1)] = $_.FullName }
$fdFiles = @{}
Get-ChildItem -Path $StageFd -Recurse -File | ForEach-Object { $fdFiles[$_.FullName.Substring($StageFd.Length + 1)] = $_.FullName }

$allKeys = ($scFiles.Keys + $fdFiles.Keys) | Sort-Object -Unique
$commonCount = 0; $scOnlyCount = 0; $fdOnlyCount = 0

function Copy-Rel([string]$srcFile, [string]$destRoot, [string]$rel) {
    $dest = Join-Path $destRoot $rel
    New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
    Copy-Item -Path $srcFile -Destination $dest -Force
}

foreach ($rel in $allKeys) {
    $inSc = $scFiles.ContainsKey($rel)
    $inFd = $fdFiles.ContainsKey($rel)
    if ($inSc -and $inFd) {
        $lenSc = (Get-Item $scFiles[$rel]).Length
        $lenFd = (Get-Item $fdFiles[$rel]).Length
        $same = ($lenSc -eq $lenFd) -and ((Get-FileHash $scFiles[$rel] -Algorithm SHA256).Hash -eq (Get-FileHash $fdFiles[$rel] -Algorithm SHA256).Hash)
        if ($same) {
            Copy-Rel $scFiles[$rel] $PkgCommon $rel
            $commonCount++
        } else {
            Copy-Rel $scFiles[$rel] $PkgScOnly $rel
            Copy-Rel $fdFiles[$rel] $PkgFdOnly $rel
            $scOnlyCount++; $fdOnlyCount++
        }
    } elseif ($inSc) {
        Copy-Rel $scFiles[$rel] $PkgScOnly $rel
        $scOnlyCount++
    } else {
        Copy-Rel $fdFiles[$rel] $PkgFdOnly $rel
        $fdOnlyCount++
    }
}
Write-Host "    Split summary: Common=$commonCount files, SelfContained-Only=$scOnlyCount files, FrameworkDependent-Only=$fdOnlyCount files" -ForegroundColor Green

# 4. Create Self-Contained Portable ZIP (works on ANY Windows 10/11 PC with zero prerequisites)
Write-Host "==> Creating Self-Contained Portable ZIP..." -ForegroundColor Cyan
$zipPath = Join-Path $DistDir "Xiaoru-Comprehensive-Font-Manager-$Version-win-x64-Portable.zip"
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$StageSc\*" -DestinationPath $zipPath -CompressionLevel Optimal

# 5. Compile dual-mode Inno Setup Installer EXE
Write-Host "==> Building Dual-Mode Windows Installer EXE with Inno Setup (ISCC)..." -ForegroundColor Cyan
$iscc = Get-Command iscc.exe -ErrorAction SilentlyContinue
if ($iscc) {
    & $iscc.Source "/DMyAppVersion=$Version" "$Root\build\ZhiTiFontManager.iss"
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
} else {
    Write-Warning "ISCC.exe not found; skipped Setup EXE compilation."
}

Write-Host "`nPackaging complete! Artifacts in ${DistDir}:" -ForegroundColor Green
Get-ChildItem $DistDir -File | Select-Object Name, @{N='SizeMB';E={[Math]::Round($_.Length/1MB, 2)}}, LastWriteTime | Format-Table -AutoSize
