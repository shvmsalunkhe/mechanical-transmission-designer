<#
  Runs the local robot tester on the designer page. Costs no Claude tokens: it is an ordinary
  program on this PC. Writes tools\tester\report.md and opens it.
    .\tools\tester\run-tester.ps1                 # about 10 minutes
    .\tools\tester\run-tester.ps1 -Rounds 200     # longer, finds rarer problems
#>
param([int]$Rounds = 40, [int]$Seed = (Get-Random -Maximum 100000))
Set-Location $PSScriptRoot
$node = @((Get-Command node -ErrorAction SilentlyContinue).Source, "$PSScriptRoot\..\..\..\mtd-patch\node-v20.18.1-win-x64\node.exe") |
    Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $node) { Write-Host 'Node.js is needed: winget install OpenJS.NodeJS.LTS'; exit 1 }
if (-not (Test-Path node_modules\playwright-core)) {
    $npm = Join-Path (Split-Path $node) 'npm.cmd'
    $env:Path = (Split-Path $node) + ';' + $env:Path
    & $npm install --no-audit --no-fund
    if (-not (Test-Path node_modules\playwright-core)) { Write-Host 'could not install playwright-core'; exit 1 }
}
& $node tester.js $Rounds $Seed
if (Test-Path report.md) { Invoke-Item report.md }
