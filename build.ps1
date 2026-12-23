# Windows x64, PowerShell 7, .NET 10 SDK and the NativeAOT C++ toolchain.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    # Never pick up artifacts from another checkout or a previous release.
    $root = Join-Path $PSScriptRoot ("artifacts/" + [Guid]::NewGuid().ToString("N"))
    $build = Join-Path $root "build"
    $helper = Join-Path $root "component/TunnelLabLauncher.exe"
    $common = @("-c","Release","-r","win-x64","--artifacts-path",$build,"-p:UseSharedCompilation=false")
    dotnet publish launcher/TunnelLabLauncher.csproj @common -o (Split-Path $helper)
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $helper -PathType Leaf)) { throw "Component build failed" }

    $common += "-p:RouteScopeHelper=$helper"
    dotnet build tests/Tests.csproj @common -o "$root/checks"
    if ($LASTEXITCODE) { throw "Test build failed" }
    & "$root/checks/Tests.exe"
    if ($LASTEXITCODE) { throw "Checks failed" }
    Write-Host "Running WPF interface smoke checks"
    & "$root/checks/Tests.exe" --ui-smoke
    if ($LASTEXITCODE) { throw "WPF interface smoke checks failed" }

    dotnet publish src/TunnelLab.csproj @common -o "$root/app" --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$root/app/TunnelLab.exe")) { throw "App build failed" }
    Write-Host "RouteScope build: $root/app/TunnelLab.exe"
    Write-Host "Component SHA-256: $((Get-FileHash -LiteralPath $helper).Hash)"
} finally {
    Pop-Location
}
