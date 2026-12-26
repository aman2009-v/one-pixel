param([string]$InnoCompiler = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish src/Jpixel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
    if ($LASTEXITCODE -ne 0) { throw 'Jpixel publish failed.' }
    & $InnoCompiler Jpixel.iss
    if ($LASTEXITCODE -ne 0) { throw 'Jpixel installer build failed.' }
}
finally { Pop-Location }
