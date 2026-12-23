param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference='Stop'
$previous=$env:STICK_GAME_DIR
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $env:STICK_GAME_DIR=(Resolve-Path -LiteralPath $GameDir).Path
    $m="$env:STICK_GAME_DIR/StickFight_Data/Managed"
    $csc="$env:WINDIR/Microsoft.NET/Framework/v4.0.30319/csc.exe"
    & $csc /nologo /noconfig /nostdlib "/reference:$m/mscorlib.dll" "/reference:$m/System.dll" "/reference:$m/System.Core.dll" /out:obj\MonoCheck.exe tests\MonoCheck.cs
    if ($LASTEXITCODE) { throw 'Host compilation failed' }
    python tests/mono_check.py "$env:STICK_GAME_DIR"
    if ($LASTEXITCODE) { throw 'Mono component load failed' }
    & $csc /nologo /out:obj\GameChecks.exe tests\GameChecks.cs EventRules.cs
    if ($LASTEXITCODE) { throw 'Rule checks compilation failed' }
    ./obj/GameChecks.exe
    if ($LASTEXITCODE) { throw 'Game checks failed' }
    python tests/smoke.py
    if ($LASTEXITCODE) { throw 'Link checks failed' }
} finally {
    Pop-Location
    $env:STICK_GAME_DIR=$previous
}
