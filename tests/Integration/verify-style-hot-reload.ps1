param([int]$TimeoutSeconds = 90)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$work = Join-Path $repo ('out/style-hotreload-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($work) | Out-Null
# Freeze framework references for the session; unrelated concurrent builds must not change their assembly versions.
foreach ($project in @('BubuUI.Rendering', 'BubuUI.Compiler.Generator')) {
    dotnet build (Join-Path $repo "src/$project/$project.csproj") --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Could not build $project" }
}
[IO.Directory]::CreateDirectory((Join-Path $work 'lib')) | Out-Null
Copy-Item (Join-Path $repo 'src/BubuUI.Rendering/bin/Debug/net11.0/*.dll') (Join-Path $work 'lib')
Copy-Item (Join-Path $repo 'src/BubuUI.Compiler.Generator/bin/Debug/netstandard2.0/BubuUI.Compiler.Generator.dll') (Join-Path $work 'lib')
function Write-Source($name, $text) { [IO.File]::WriteAllText((Join-Path $work $name), $text) }
# Exercise the shipped targets independently of the repository's watch/build wiring.
Write-Source 'Directory.Build.targets' '<Project />'
Write-Source 'Smoke.csproj' @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType><DefaultItemExcludes>`$(DefaultItemExcludes);state.*;stop;watch*.log</DefaultItemExcludes></PropertyGroup>
  <ItemGroup>
    <Reference Include="lib/*.dll" />
    <Analyzer Include="lib/BubuUI.Compiler.Generator.dll" />
  </ItemGroup>
  <Import Project="$repo/src/BubuUI.Compiler.Generator/build/BubuUI.Compiler.Generator.targets" />
</Project>
"@
Write-Source 'Program.cs' @'
using BubuUI;
using BubuUI.Controls;
using BubuUI.Rendering;
using System.Globalization;
using System.Text.Json;
using Smoke;
Styling.Provider = new StyleRegistry();
using var view = new Page();
using var host = new HeadlessRoot(view);
var identity = Guid.NewGuid().ToString();
while (!File.Exists("stop")) {
    host.UpdateLayout();
    var state = JsonSerializer.Serialize(new { identity, width = view.Box!.Width.ToString(CultureInfo.InvariantCulture), radius = view.Button!.CornerRadius, revision = HotReload.StyleRevision, count = view.Count });
    try { File.WriteAllText("state.json", state); } catch (IOException) { }
    Thread.Sleep(50);
}
'@
Write-Source 'Skin.bui' @'
@namespace Smoke
@using BubuUI.Controls
@template Button
<Border />
'@
$page = @'
@namespace Smoke
@using BubuUI
@using BubuUI.Controls
@styles SmokeStyles
<StackPanel>
    <Border Ref={Box} Class="mark" />
    <Button Ref={Button} Style="Theme: resource(SmokeStyles.Round);" />
</StackPanel>
@code {
    public Border? Box;
    public Button? Button;
    public int Count = 17;
}
'@
$bss = @'
@namespace Smoke
@class SmokeStyles
@using BubuUI.Controls
Border.mark { Width: 40; }
@theme Round for Button { Template: template(Skin); CornerRadius: 5; }
'@
Write-Source 'Page.bui' $page
Write-Source 'styles.bss' $bss
$inputs = (dotnet msbuild (Join-Path $work 'Smoke.csproj') -getItem:UpToDateCheckInput,AdditionalFiles | Out-String | ConvertFrom-Json).Items
if ($LASTEXITCODE -ne 0) { throw 'Could not evaluate template build inputs' }
foreach ($name in @('Page.bui', 'Skin.bui', 'styles.bss')) {
    $expected = Join-Path $work $name
    if ($expected -notin $inputs.UpToDateCheckInput.FullPath -or $expected -notin $inputs.AdditionalFiles.FullPath) {
        throw "Missing compiler or IDE build input: $name"
    }
}
$watch = $null
function Wait-State([scriptblock]$predicate, [string]$label) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        if ($watch.HasExited) { throw "dotnet watch exited during $label. See $work/watch.log" }
        try {
            $state = Get-Content (Join-Path $work 'state.json') -Raw -ErrorAction Stop | ConvertFrom-Json
            if (& $predicate $state) { Write-Host "$label passed: $($state | ConvertTo-Json -Compress)"; return $state }
        } catch [System.IO.IOException] { } catch [System.Management.Automation.ItemNotFoundException] { } catch [System.ArgumentException] { }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timed out: $label. See $work/watch.log and watch-error.log"
}
try {
    $watch = Start-Process dotnet -ArgumentList @('watch', '--non-interactive', '--project', (Join-Path $work 'Smoke.csproj'), 'run') -WorkingDirectory $work -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $work 'watch.log') -RedirectStandardError (Join-Path $work 'watch-error.log')
    $initial = Wait-State { param($s) $s.width -eq '40' -and $s.radius -eq 5 } 'initial state'
    $identity = $initial.identity
    Write-Source 'styles.bss' ($bss.Replace('Width: 40', 'Width: 90').Replace('CornerRadius: 5', 'CornerRadius: 12'))
    $null = Wait-State { param($s) $s.identity -eq $identity -and $s.width -eq '90' -and $s.radius -eq 12 -and $s.count -eq 17 } 'BSS and theme update without restart'
    Write-Source 'styles.bss' ($bss.Replace('Border.mark { Width: 40; }', '').Replace('CornerRadius: 5', 'CornerRadius: 12'))
    $null = Wait-State { param($s) $s.identity -eq $identity -and $s.width -eq 'NaN' -and $s.radius -eq 12 } 'remove last rule'
    Write-Source 'Page.bui' ($page.Replace('@styles SmokeStyles', '@styles SmokeStyles' + "`n@style { Border.mark { Width: 130; } }"))
    $null = Wait-State { param($s) $s.identity -eq $identity -and $s.width -eq '130' -and $s.count -eq 17 } 'add local style'
    Write-Source 'Page.bui' ($page.Replace('@styles SmokeStyles', ''))
    $null = Wait-State { param($s) $s.identity -eq $identity -and $s.width -eq 'NaN' -and $s.count -eq 17 } 'remove import and local style'
    # A fresh process must compile edits made after Hot Reload, without Clean.
    $watch.Kill($true)
    if (!$watch.WaitForExit(5000)) { throw 'Could not stop the watch session' }
    Write-Source 'Page.bui' ($page.Replace('Count = 17', 'Count = 23'))
    Write-Source 'styles.bss' ($bss.Replace('Width: 40', 'Width: 170').Replace('CornerRadius: 5', 'CornerRadius: 19'))
    dotnet build (Join-Path $work 'Smoke.csproj') --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build after Hot Reload failed' }
    $watch = Start-Process dotnet -ArgumentList @((Join-Path $work 'bin/Debug/net11.0/Smoke.dll')) -WorkingDirectory $work -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $work 'restart.log') -RedirectStandardError (Join-Path $work 'restart-error.log')
    $null = Wait-State { param($s) $s.identity -ne $identity -and $s.width -eq '170' -and $s.radius -eq 19 -and $s.count -eq 23 } 'fresh build after Hot Reload without Clean'
    Write-Host "Style hot reload verified. Artifacts: $work"
} finally {
    Write-Source 'stop' ''
    if ($watch -and !$watch.HasExited) {
        # Only terminate the process tree launched by this verification script.
        try { $watch.Kill($true); $null = $watch.WaitForExit(5000) }
        catch { if (!$watch.HasExited) { throw } }
    }
}
