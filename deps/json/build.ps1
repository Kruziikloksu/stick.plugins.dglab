# Compile the unmodified Json.NET sources with the Unity-compatible feature set.
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    New-Item -ItemType Directory -Force obj | Out-Null
    $zip = 'obj/jsonnet-13.0.3.zip'
    if (!(Test-Path -LiteralPath $zip)) {
        Invoke-WebRequest 'https://codeload.github.com/JamesNK/Newtonsoft.Json/zip/refs/tags/13.0.3' -OutFile $zip
    }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne 'A71F1236C1E521976481D657524ABB489561EDDE5F68E24F29AC3A5CE481EB05') {
        throw "Json.NET source archive hash mismatch"
    }
    Expand-Archive -LiteralPath $zip -DestinationPath obj/jsonnet -Force
    dotnet build deps/json/StickDg.Json.csproj -c Release
    if ($LASTEXITCODE) { throw "Json.NET build failed" }
    Copy-Item -LiteralPath deps/json/bin/Release/net35/StickDg.Json.dll -Destination deps/json/
} finally { Pop-Location }
