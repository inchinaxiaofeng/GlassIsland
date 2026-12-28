[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\.build'),
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath "$framework\csc.exe")) {
    $framework = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 first.' }
$out = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$app = Join-Path $out 'ClawdIsland.exe'
$setup = Join-Path $out 'ClawdIsland-Setup.exe'
$refs = @('PresentationCore','PresentationFramework','WindowsBase','UIAutomationClient','UIAutomationTypes') | ForEach-Object { "/r:$framework\WPF\$_.dll" }
$refs += @('/r:System.Xaml.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll')
$win = @('/target:winexe',"/win32icon:$PSScriptRoot\Island.ico","/win32manifest:$PSScriptRoot\app.manifest")
$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File).FullName
$resources = foreach ($key in 'claude','codex','antigravity') {
    "/resource:$PSScriptRoot\Assets\$key.png,Agents.$key.png"
}
$resources += "/resource:$PSScriptRoot\TeamMail.py,TeamMail.py"
$installer = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll',"/resource:$app,ClawdIsland.exe","$PSScriptRoot\Setup\Setup.cs")

function Invoke-IslandCompiler([string[]]$Options) {
    & $compiler /nologo /codepage:65001 /langversion:5 /optimize+ $Options
    if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
}

Invoke-IslandCompiler ($refs + $win + $resources + @('/main:ClawdIsland.Program',"/out:$app") + $sources)
Invoke-IslandCompiler ($win + @("/out:$setup") + $installer)

if ($Test) {
    if (Get-Command python.exe -ErrorAction SilentlyContinue) {
        & python.exe -I -B -S "$PSScriptRoot\Tests\TeamMailTests.py"
        if ($LASTEXITCODE -ne 0) { throw 'Team mail tests failed.' }
    } else { Write-Warning 'Python not installed, skipping optional team mail tests.' }
    foreach ($name in 'Hud','Placement','Mail','ClaudeResume','ClaudeTerminal','AntigravityWindow') {
        $unit = if ($name -eq 'Placement') { 'Desktop' } elseif ($name -eq 'Mail') { 'AgentMailStore' } else { $name }
        $exe = Join-Path $out "$($name)Tests.exe"
        $parts = @("$PSScriptRoot\$unit.cs")
        if ($name -eq 'Hud') { $parts += @("$PSScriptRoot\ClaudeTerminal.cs","$PSScriptRoot\AntigravityWindow.cs") }
        if ($name -in 'Hud','ClaudeTerminal') { $parts += @("$PSScriptRoot\ClaudeResume.cs","$PSScriptRoot\AgentTerminal.cs") }
        if ($name -eq 'AntigravityWindow') { $parts += @("$PSScriptRoot\ClaudeTerminal.cs","$PSScriptRoot\ClaudeResume.cs") }
        Invoke-IslandCompiler ($refs + @('/target:exe',"/out:$exe","$PSScriptRoot\Tests\$($name)Tests.cs") + $parts)
        & $exe
        if ($LASTEXITCODE -ne 0) { throw "$name tests failed." }
    }
    $preview = Join-Path $out 'Preview.exe'
    Invoke-IslandCompiler ($refs + $resources + @('/target:exe','/main:ClawdIsland.Island',"/out:$preview","$PSScriptRoot\Tests\Preview.cs") + $sources)
    & $preview (Join-Path $out 'previews')
    if ($LASTEXITCODE -ne 0) { throw 'Preview rendering failed.' }

    # Compile a console copy into a fresh directory. SETUP_TEST redirects both
    # install paths here. No interaction with the real installation or HUD.
    $sandbox = [IO.Directory]::CreateDirectory((Join-Path $out ([Guid]::NewGuid().ToString('N')))).FullName
    $testSetup = Join-Path $sandbox 'TestSetup.exe'
    Invoke-IslandCompiler (@('/target:exe','/define:SETUP_TEST',"/out:$testSetup") + $installer)
    $target = Join-Path $sandbox 'setup-test\ClawdStudio\Island\ClawdIsland.exe'
    $link = Join-Path $sandbox 'setup-test\Clawd Island.lnk'
    foreach ($phase in 'install','update') {
        & $testSetup --quiet --no-start
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $link) -or
            (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $app).Hash) {
            throw "Setup $phase failed."
        }
    }
    $sentinel = Join-Path (Split-Path -Parent $target) 'keep.txt'
    Set-Content -LiteralPath $sentinel -Value 'preserve'
    & $testSetup --quiet --uninstall
    if ($LASTEXITCODE -ne 0 -or (Test-Path -LiteralPath $target) -or
        (Test-Path -LiteralPath $link) -or !(Test-Path -LiteralPath $sentinel)) { throw 'Uninstall failed.' }
    Write-Host 'Passed isolated install, update, uninstall and unrelated file preservation.'
}
Write-Host "App      $app"
Write-Host "Setup    $setup"
