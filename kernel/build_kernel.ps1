<#
.SYNOPSIS
  Builds the frozen CAD kernel (kernel\out\mtd-kernel\mtd-kernel.exe) from the scripts in this folder.

  The kernel is Python + CadQuery/OpenCascade frozen with PyInstaller, so end users need no
  Python. It is rebuilt only when a kernel script changed (hash stored in out\mtd-kernel\kernel-src.sha256),
  then checked for parity against the Python scripts.

  Needs a Python with cadquery and pyinstaller:  -Python <path>  or  $env:MTD_PY.
#>
param([string]$Python = $env:MTD_PY, [switch]$Force)
$ErrorActionPreference = 'Continue'   # native tools write progress to stderr; failures are checked by exit code
Set-Location $PSScriptRoot; [Environment]::CurrentDirectory = $PSScriptRoot   # native tools use the process directory
if (-not $Python) { $Python = Join-Path $env:USERPROFILE '.abacusai-bot\shell-python\Scripts\python.exe' }

$src = Get-ChildItem *.py, mtd-kernel.spec | Where-Object Name -notlike 'test_*' | Sort-Object Name
$hash = ($src | ForEach-Object { (Get-FileHash $_.FullName -Algorithm SHA256).Hash + '  ' + $_.Name }) -join "`n"
$hash = (Get-FileHash -InputStream ([IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($hash)))).Hash
$stamp = Join-Path $PSScriptRoot 'out\mtd-kernel\kernel-src.sha256'
if (-not $Force -and (Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq $hash -and (Test-Path 'out\mtd-kernel\mtd-kernel.exe')) {
    Write-Host "kernel up to date ($hash)"; exit 0
}

if (-not (Test-Path $Python)) { throw "CadQuery Python not found ($Python). Pass -Python or set MTD_PY." }
Write-Host "building kernel with $Python ..."
cmd /c "`"$Python`" -m PyInstaller --noconfirm --clean --distpath out --workpath build mtd-kernel.spec > build.log 2>&1"
if ($LASTEXITCODE -ne 0) { Get-Content build.log -Tail 30; throw 'PyInstaller failed (kernel\build.log)' }

# drop build-only files (headers, static libs) to keep the installer small
$int = 'out\mtd-kernel\_internal'
if (Test-Path "$int\casadi\include") { Remove-Item -Recurse -Force "$int\casadi\include" }
Get-ChildItem $int -Recurse -Include *.a, *.lib, *.h -File | Remove-Item -Force

$v = & 'out\mtd-kernel\mtd-kernel.exe' version
if ($LASTEXITCODE -ne 0 -or $v -notmatch 'cadquery') { throw "kernel does not start: $v" }
Write-Host "kernel: $v"

& $Python parity_kernel.py . out\mtd-kernel\mtd-kernel.exe | Where-Object { $_ -notmatch '^\{"file' }
if ($LASTEXITCODE -ne 0) { throw 'kernel parity check failed' }
[IO.File]::WriteAllText($stamp, $hash)
"{0:N0} MB" -f ((Get-ChildItem out\mtd-kernel -Recurse | Measure-Object Length -Sum).Sum / 1MB)
