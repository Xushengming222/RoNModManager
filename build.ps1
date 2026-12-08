$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish .\ModManager.csproj -c Release -r win-x64 --self-contained false -o .\publish -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if (!(Test-Path -LiteralPath '.\tools\repak.exe') -or !(Test-Path -LiteralPath '.\tools\oo2core_9_win64.dll')) {
        Write-Warning 'Build completed. Configure optional local PAK tools before using PAK decoding or self-tests; see tools/README.md.'
    }
} finally { Pop-Location }
