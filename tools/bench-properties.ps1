param([string]$Baseline = 'e805ddf9d518dab086bfbef4ad8aa785246f3fd5')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('bubuui-property-bench-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$archive = Join-Path $scratch 'baseline.zip'
git -C $repo archive --format=zip "--output=$archive" $Baseline global.json Directory.Build.props Directory.Build.targets src/BubuUI.Runtime
if ($LASTEXITCODE -ne 0) { throw 'Baseline archive failed.' }
$baselineRoot = Join-Path $scratch 'baseline'
Expand-Archive -LiteralPath $archive -DestinationPath $baselineRoot
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'property-update-benchmark.cs') -Raw
foreach ($variant in @('baseline', 'current')) {
    $project = Join-Path $scratch $variant'-runner'
    New-Item -ItemType Directory -Path $project | Out-Null
    $runtimeRoot = if ($variant -eq 'baseline') { $baselineRoot } else { $repo }
    $runtime = [System.Security.SecurityElement]::Escape((Join-Path $runtimeRoot 'src/BubuUI.Runtime/BubuUI.Runtime.csproj'))
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><ProjectReference Include="$runtime" /></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $project 'Bench.csproj') -Encoding utf8
    $code = if ($variant -eq 'baseline') { $source.Replace('UiProperty', 'StyledProperty') } else { $source }
    Set-Content -LiteralPath (Join-Path $project 'Program.cs') -Value $code -Encoding utf8
    Write-Output "=== $variant ($Baseline baseline) ==="
    dotnet run --project (Join-Path $project 'Bench.csproj') -c Release --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "$variant benchmark failed." }
}
Write-Output "Reproduction files: $scratch"
