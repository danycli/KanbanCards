# Installs, updates and removes the real app, so it only runs on a throwaway machine such as GitHub Actions.
$ErrorActionPreference = "Stop"
if ($env:GITHUB_ACTIONS -ne "true") { throw "This would replace the Kanban Cards on this PC. It is meant for GitHub Actions." }

[xml]$props = Get-Content (Join-Path $PSScriptRoot "..\Directory.Build.props")
$version = $props.Project.PropertyGroup.Version
$setup = Join-Path $PSScriptRoot "Output\$version\KanbanCardsSetup.exe"
$folder = "$env:LOCALAPPDATA\Programs\KanbanCards"
$data = "$env:LOCALAPPDATA\KanbanCards"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\KanbanCards"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$desktop = Join-Path ([Environment]::GetFolderPath("DesktopDirectory")) "Kanban Cards.lnk"
$startMenu = Join-Path ([Environment]::GetFolderPath("Programs")) "Kanban Cards.lnk"

function Check([string]$What, [bool]$Ok) {
    if (-not $Ok) {
        Get-Content "$env:TEMP\kanban_setup_debug.log" -ErrorAction SilentlyContinue | Write-Host
        throw "FAILED: $What"
    }
    Write-Host "  ok  $What"
}
function Install([string]$File, [string[]]$More = @()) {
    $time = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process $File (@("/SILENT", "/NORESTART") + $More) -PassThru
    if (-not $process.WaitForExit(180000)) { throw "Setup did not finish" }
    Check "setup finished ($([int]$time.Elapsed.TotalSeconds) s)" ($process.ExitCode -eq 0)
}
function StartupEntry { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).KanbanCards }
function RunApp([string]$In) {
    $process = Start-Process "$In\KanbanCards.exe" -PassThru
    Start-Sleep 10
    Check "the app starts and stays open" (-not $process.HasExited)
    Check "the app created its database" (Test-Path "$data\KanbanCards.db")
    Stop-Process $process -Force
    $process.WaitForExit()
}
function Uninstall([string]$In) {
    # Read what Windows would run, as Settings > Apps does.
    $command = (Get-ItemProperty $uninstallKey).QuietUninstallString
    Check "Windows knows the uninstaller" ($command -eq "`"$In\uninstall.exe`" --uninstall /SILENT")
    Start-Process "$In\uninstall.exe" "--uninstall /SILENT" -Wait
    for ($i = 0; $i -lt 60 -and (Test-Path "$In\KanbanCards.exe"); $i++) { Start-Sleep 1 }
    for ($i = 0; $i -lt 60 -and (Get-Process uninstall -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
    Check "shortcuts and registry entries are gone" (-not ((Test-Path $desktop) -or (Test-Path $startMenu) -or (Test-Path $uninstallKey) -or (StartupEntry)))
    Check "cards are kept" (Test-Path "$data\KanbanCards.db")
}

Write-Host "Update from the published release"
$old = Join-Path $env:RUNNER_TEMP "KanbanCardsSetup.exe"
Invoke-WebRequest "https://github.com/danycli/KanbanCards/releases/latest/download/KanbanCardsSetup.exe" -OutFile $old
Install $old
RunApp $folder
Remove-Item $desktop
if (StartupEntry) { Remove-ItemProperty $runKey KanbanCards }
'{ "AnimationSpeed": 42, "StartWithWindows": false }' | Set-Content "$data\settings.json"
Install $setup
$settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
Check "settings are kept" ($settings.AnimationSpeed -eq 42 -and $settings.StartWithWindows -eq $false)
Check "removed shortcut and startup entry stay removed" (-not ((Test-Path $desktop) -or (StartupEntry)))
Check "Windows shows version $version" ((Get-ItemProperty $uninstallKey).DisplayVersion -eq $version)
Check "the uninstaller is small" ((Get-Item "$folder\uninstall.exe").Length -lt 1MB)
RunApp $folder
Uninstall $folder
Check "the program folder is gone" (-not (Test-Path $folder))

Write-Host "New installation in another folder"
$other = Join-Path $env:RUNNER_TEMP "My Tools\Kanban Cards"
New-Item -ItemType Directory $other -Force | Out-Null
"mine" | Set-Content "$other\my-own-file.txt"
Install $setup @("/DIR=`"$other`"")
Check "shortcuts and startup entry exist" ((Test-Path $desktop) -and (Test-Path $startMenu) -and (StartupEntry) -eq "`"$other\KanbanCards.exe`"")
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($desktop)
Check "the shortcut opens the app" ($link.TargetPath -eq "$other\KanbanCards.exe")
RunApp $other
Uninstall $other
Check "only the user's own file is left" ((Get-ChildItem $other -Recurse -File).Name -eq "my-own-file.txt")

Write-Host "All installer checks passed."
