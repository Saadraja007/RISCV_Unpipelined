# Regenerates every test folder under Tests\ from rv_gen.cs
#   powershell -ExecutionPolicy Bypass -File Tests\tools\gen_tests.ps1
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $here 'rv_gen.cs')) -Language CSharp
[RvGen]::Generate($root, (Join-Path $here 'load_mem.tcl'))
