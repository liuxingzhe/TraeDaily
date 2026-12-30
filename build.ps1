param([switch]$Test, [switch]$Release)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$pf86 = [Environment]::GetFolderPath('ProgramFilesX86')
$roots = @("$env:ProgramFiles\Microsoft Visual Studio", "$pf86\Microsoft Visual Studio")
$compiler = $roots | ForEach-Object {
    Get-Item "$_\*\*\MSBuild\Current\Bin\Roslyn\csc.exe" -ErrorAction SilentlyContinue
} | Sort-Object { $_.VersionInfo.FileVersionRaw } -Descending | Select-Object -First 1
$metadata = Get-Item "$pf86\Windows Kits\10\UnionMetadata\10.*\Windows.winmd" |
    Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
if (!$compiler -or !$metadata) { throw 'Requires Visual Studio 2022 Build Tools and Windows 10/11 SDK.' }
$libs = 'System','System.Core','Microsoft.CSharp','System.Drawing','System.Runtime',
    'System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime',
    'System.Threading.Tasks','System.Collections','System.Xml','System.Xaml',
    'WPF\PresentationCore','WPF\PresentationFramework','WPF\WindowsBase'
$refs = $libs | ForEach-Object { "/r:$fx\$_.dll" }
$options = @('/nologo','/noconfig','/optimize+','/deterministic+','/langversion:10','/platform:x64','/codepage:65001',
    '/utf8output',"/r:$($metadata.FullName)") + $refs
$files = @(Get-ChildItem src\*.cs | ForEach-Object FullName)
New-Item -ItemType Directory -Force -Path obj | Out-Null
if (!(Test-Path src\app.ico) -or (Get-Item tools\Icon.cs).LastWriteTime -gt (Get-Item src\app.ico).LastWriteTime) {
    & $compiler.FullName /nologo /target:exe /out:obj\Icon.exe tools\Icon.cs
    if ($LASTEXITCODE) { throw 'Icon build failed.' }
    & .\obj\Icon.exe
    if ($LASTEXITCODE) { throw 'Icon generation failed.' }
}
if (Test-Path src\Main.xaml) { $options += '/resource:src\Main.xaml,Main.xaml' }
if (Test-Path src\app.ico) { $options += '/win32icon:src\app.ico' }
if ($Test) {
    & $compiler.FullName @options /target:exe /main:Tests /out:obj\Tests.exe @files tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed.' }
    & .\obj\Tests.exe
    if ($LASTEXITCODE) { throw 'Test failed.' }
} else {
    $output = 'TraeDaily.exe'
    if ($Release) {
        New-Item -ItemType Directory -Force -Path dist | Out-Null
        $output = 'dist\TraeDaily.exe'
    }
    & $compiler.FullName @options /target:winexe "/out:$output" @files
    if ($LASTEXITCODE) { throw 'Build failed.' }
    if ($Release) {
        $zip = 'dist\TraeDaily-win-x64.zip'
        Compress-Archive -LiteralPath $output -DestinationPath $zip -Force
        Get-FileHash -Algorithm SHA256 -LiteralPath $output,$zip | ForEach-Object {
            $_.Hash.ToLowerInvariant() + '  ' + (Split-Path $_.Path -Leaf)
        } | Set-Content -Encoding ASCII -LiteralPath 'dist\SHA256SUMS.txt'
    }
    Get-Item -LiteralPath $output | Select-Object FullName,Length,LastWriteTime
}
