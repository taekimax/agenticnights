# Build a local x64 .NET Framework executable. -Test runs isolated diagnostics.
[CmdletBinding()]
param([switch]$Test)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $common = @('/nologo','/warnaserror+','/target:winexe','/platform:x64','/codepage:65001',
        '/r:System.Net.Http.dll','/r:System.Management.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        '/win32icon:AgenticNights.ico')
    $sources = @('AgenticNights.cs','TrayMenu.cs','AppUpdates.cs','Tests\UpdateTests.cs','Tests\MenuTest.cs','DisplayOutputs.cs',
        'BatteryPolicy.cs','Tests\BatteryTests.cs','WindowsInput.cs','Workflow.cs',
        'Tests\WorkflowTests.cs','SoftLock.cs','Preferences.cs','LockWindows.cs','Curtain.cs')
    New-Item -ItemType Directory -Path .build -Force | Out-Null
    & $compiler @common /out:.build\AgenticNights.exe @sources
    if ($LASTEXITCODE -ne 0) { throw 'Windows build failed' }
    Get-FileHash .build\AgenticNights.exe
    if ($Test) {
        & $compiler @common /out:.build\Probe.exe Tests\Probe.cs Curtain.cs SoftLock.cs Preferences.cs LockWindows.cs
        if ($LASTEXITCODE -ne 0) { throw 'Hidden UI test build failed' }
        Push-Location .build
        try {
            foreach ($option in @('--update-test','--workflow-test','--battery-test','--menu-test','--icon-test','--cover-test')) {
                & .\AgenticNights.exe $option | ForEach-Object { $_ }
                if ($LASTEXITCODE -ne 0) { throw "$option failed with exit code $LASTEXITCODE" }
            }
            & .\Probe.exe | ForEach-Object { $_ }
            if ($LASTEXITCODE -ne 0) { throw 'Hidden dialog checks failed' }
        } finally { Pop-Location }
    }
} finally { Pop-Location }
