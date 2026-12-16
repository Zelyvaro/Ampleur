# Teste le moteur puis fabrique dist\Ampleur.exe
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
dotnet build "$root\tests\Tests.csproj" -c Release -nologo -v q
if ($LASTEXITCODE) { throw 'Compilation des tests impossible' }
$test = Join-Path $env:TEMP ('ampleur-test-' + [guid]::NewGuid().ToString('N'))
& "$root\tests\bin\Release\net48\Tests.exe" $test
$code = $LASTEXITCODE
if (Test-Path $test) { Remove-Item $test -Recurse -Force -Confirm:$false }
if ($code) { throw 'Un test a echoue' }
dotnet build "$root\src\Ampleur.csproj" -c Release -nologo -v q
if ($LASTEXITCODE) { throw 'Compilation impossible' }
New-Item -ItemType Directory -Force "$root\dist" | Out-Null
Copy-Item "$root\src\bin\Release\net48\Ampleur.exe" "$root\dist\Ampleur.exe" -Force
Get-Item "$root\dist\Ampleur.exe" | Select-Object FullName, Length
