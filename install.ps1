param(
    [string]$QueueName = "Epson R330 CMYK Bridge",
    [string]$TargetPrinter = "打印机坏 不要选",
    [string]$ServiceName = "R330InkBridge"
)

$ErrorActionPreference = "Stop"
trap {
    $errorFile = Join-Path $env:TEMP "R330InkBridge-install-error.log"
    ($_ | Out-String) | Set-Content -LiteralPath $errorFile -Encoding UTF8
    exit 1
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $arguments = @(
        "-NoProfile",
        "-ExecutionPolicy", "Bypass",
        "-File", "`"$PSCommandPath`"",
        "-QueueName", "`"$QueueName`"",
        "-TargetPrinter", "`"$TargetPrinter`"",
        "-ServiceName", "`"$ServiceName`""
    )
    $process = Start-Process -FilePath "powershell.exe" -ArgumentList $arguments -Verb RunAs -Wait -PassThru
    exit $process.ExitCode
}

$sourceExe = Join-Path $PSScriptRoot "R330InkBridge.exe"
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "R330InkBridge.exe was not found next to install.ps1."
}
if (-not (Get-PrinterDriver -Name "EPSON R330 Series" -ErrorAction SilentlyContinue)) {
    throw "EPSON R330 Series driver was not found."
}

$installDirectory = Join-Path $env:ProgramFiles "R330InkBridge"
$dataDirectory = Join-Path $env:ProgramData "R330InkBridge"
$jobsDirectory = Join-Path $dataDirectory "jobs"
$installedExe = Join-Path $installDirectory "R330InkBridge.exe"
$captureFile = Join-Path $jobsDirectory "capture.prn"
$logFile = Join-Path $dataDirectory "bridge.log"

$existingService = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existingService -and $existingService.Status -ne "Stopped") {
    Stop-Service -Name $ServiceName -Force
    $existingService.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(20))
}

New-Item -ItemType Directory -Path $installDirectory,$jobsDirectory -Force | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $installedExe -Force

$calibrationFile = Join-Path $dataDirectory "calibration.ini"
if (-not (Test-Path -LiteralPath $calibrationFile)) {
    @(
        "# R330 four-channel ink density compensation; 1.00 = original dots",
        "cyan=1.00",
        "magenta=1.00",
        "yellow=1.00",
        "black=1.00"
    ) | Set-Content -LiteralPath $calibrationFile -Encoding ASCII
}

if (-not (Get-PrinterPort -Name $captureFile -ErrorAction SilentlyContinue)) {
    Add-PrinterPort -Name $captureFile
}

$queue = Get-Printer -Name $QueueName -ErrorAction SilentlyContinue
if (-not $queue) {
    Add-Printer -Name $QueueName -DriverName "EPSON R330 Series" -PortName $captureFile -PrintProcessor "winprint" -Datatype "RAW"
} else {
    Set-Printer -Name $QueueName -DriverName "EPSON R330 Series" -PortName $captureFile -PrintProcessor "winprint" -Datatype "RAW"
}

$target = Get-Printer -Name $TargetPrinter -ErrorAction SilentlyContinue
if (-not $target) {
    $candidates = @(Get-Printer | Where-Object {
        $_.DriverName -eq "EPSON R330 Series" -and
        $_.Name -ne $QueueName -and
        $_.PortName -ne $captureFile
    })
    $legacy = $candidates | Where-Object { $_.Name -eq "Epson Stylus Photo R330" } | Select-Object -First 1
    if (-not $legacy -and $candidates.Count -eq 1) {
        $legacy = $candidates[0]
    }
    if (-not $legacy -and $candidates.Count -gt 0) {
        $legacy = $candidates[0]
    }
    if (-not $legacy) {
        throw "Target printer queue was not found: $TargetPrinter. Install the Epson R330 driver first."
    }
    Rename-Printer -Name $legacy.Name -NewName $TargetPrinter
    $target = Get-Printer -Name $TargetPrinter
}

$binaryPath = "`"$installedExe`" service `"$captureFile`" `"$TargetPrinter`" `"$logFile`""
if ($existingService) {
    Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -Name "ImagePath" -Value $binaryPath
    Set-Service -Name $ServiceName -StartupType Automatic
} else {
    New-Service -Name $ServiceName -BinaryPathName $binaryPath -DisplayName "Epson R330 CMYK Bridge" -Description "Maps R330 Y/K/Lc/Lm raster channels to a four-ink CMYK layout and forwards RAW jobs." -StartupType Automatic | Out-Null
}

Start-Service -Name $ServiceName
(Get-Service -Name $ServiceName).WaitForStatus("Running", [TimeSpan]::FromSeconds(20))

Start-Process -FilePath "rundll32.exe" -ArgumentList "printui.dll,PrintUIEntry /y /n `"$QueueName`"" -Wait -WindowStyle Hidden

Write-Host "Installed virtual queue: $QueueName (set as default printer)"
Write-Host "Target hardware queue: $TargetPrinter"
Write-Host "Service: $ServiceName (Automatic, Running)"
Write-Host "Log: $logFile"
Write-Host "Print through the virtual queue only. No test page was sent to hardware."
