$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    npm ci --prefix official --ignore-scripts --no-audit --no-fund
    if ($LASTEXITCODE) { throw "SDK install failed" }
    & .\official\node_modules\.bin\tsc --noEmit --module preserve --target es2022 --moduleResolution bundler --skipLibCheck --strict --types bun --typeRoots official/node_modules/@types official/bridge.ts
    if ($LASTEXITCODE) { throw "Bridge typecheck failed" }
    npm install --prefix obj/tooling @oven/bun-windows-x64@1.5.0 --ignore-scripts --no-audit --no-fund
    if ($LASTEXITCODE) { throw "Bun install failed" }
    & .\obj\tooling\node_modules\@oven\bun-windows-x64\bin\bun.exe build --compile --no-compile-autoload-dotenv --no-compile-autoload-bunfig --outfile obj/dglab-official.exe official/bridge.ts
    if ($LASTEXITCODE) { throw "Official relay build failed" }
    $dir = 'deps/dg-lab-server'
    $inputFile = [IO.File]::OpenRead((Resolve-Path obj/dglab-official.exe))
    try {
        $output = [IO.File]::Create((Join-Path (Resolve-Path obj) 'official.exe.gz'))
        $zip = [IO.Compression.GZipStream]::new($output,[IO.Compression.CompressionMode]::Compress)
        try { $inputFile.CopyTo($zip) } finally { $zip.Dispose() }
    } finally { $inputFile.Dispose() }
    Move-Item -Force -LiteralPath obj/official.exe.gz -Destination "$dir/official.exe.gz"
    (Get-FileHash -Algorithm SHA256 -LiteralPath obj/dglab-official.exe).Hash | Set-Content -Encoding ascii -LiteralPath "$dir/official.sha256"
} finally { Pop-Location }
