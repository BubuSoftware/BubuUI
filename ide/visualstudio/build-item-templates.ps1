param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../vscode/templates'))
$output = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$catalog = Get-Content (Join-Path $source 'catalog.json') -Raw | ConvertFrom-Json
function XmlEscape([string]$value) { [Security.SecurityElement]::Escape($value) }
foreach ($template in $catalog.templates) {
    $directory = Join-Path $output $template.id
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $items = @()
    foreach ($file in $template.files) {
        $body = [IO.File]::ReadAllText((Join-Path $source $file.source)).Replace('__NAMESPACE__', '$rootnamespace$').Replace('__NAME__', '$safeitemname$')
        [IO.File]::WriteAllText((Join-Path $directory $file.source), $body)
        $target = '$safeitemname$' + $file.suffix
        # Keep template files as AdditionalFiles; .cs is already included by SDK globs.
        $itemType = if ($file.suffix -eq '.bui.cs') { 'Compile' } else { 'AdditionalFiles' }
        $items += '<ProjectItem ReplaceParameters="true" TargetFileName="' + (XmlEscape $target) + '" ItemType="' + $itemType + '">' + (XmlEscape $file.source) + '</ProjectItem>'
    }
    # A small standard file icon, stored in each archive as required by VS templates.
    $icon = [Drawing.SystemIcons]::Application
    $stream = [IO.File]::Create((Join-Path $directory 'Template.ico'))
    try { $icon.Save($stream) } finally { $stream.Dispose() }
    $manifest = @"
<VSTemplate Version="3.0.0" Type="Item" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
  <TemplateData>
    <Name>$(XmlEscape $template.label)</Name>
    <Description>$(XmlEscape $template.description)</Description>
    <Icon>Template.ico</Icon>
    <ProjectType>CSharp</ProjectType>
    <DefaultName>$(XmlEscape ($template.defaultName + $template.files[0].suffix))</DefaultName>
    <ProvideDefaultName>true</ProvideDefaultName>
    <SortOrder>100</SortOrder>
  </TemplateData>
  <TemplateContent>
    $($items -join "`n    ")
  </TemplateContent>
</VSTemplate>
"@
    [IO.File]::WriteAllText((Join-Path $directory 'Template.vstemplate'), $manifest)
    $zip = Join-Path $output ($template.id + '.zip')
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    [IO.Compression.ZipFile]::CreateFromDirectory($directory, $zip)
}
