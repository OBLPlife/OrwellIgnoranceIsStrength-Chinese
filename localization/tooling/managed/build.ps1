param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$original = Join-Path $projectRoot 'steam-original/Ignorance_Data/Managed'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$toolOutput = Join-Path $output 'tool'
$runtimeOutput = Join-Path $output 'runtime'
[void][IO.Directory]::CreateDirectory($runtimeOutput)
dotnet build (Join-Path $PSScriptRoot 'OrwellZhBuild.csproj') -c Release -o $toolOutput --nologo
if ($LASTEXITCODE -ne 0) { throw '离线合并器编译失败。' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'UnityEngine.dll', 'UnityEngine.UI.dll', 'Assembly-CSharp.dll')
$arguments = @('/nologo', '/target:library', '/optimize+', '/noconfig', '/nostdlib+', '/utf8output', '/codepage:65001', ('/out:' + (Join-Path $runtimeOutput 'OrwellZH.Runtime.dll')))
foreach ($name in $references) { $arguments += '/reference:' + (Join-Path $original $name) }
$arguments += Join-Path $PSScriptRoot 'Evidence.cs'
$arguments += Join-Path $PSScriptRoot 'Captions.cs'
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Unity 5.6 游戏内助手编译失败。' }
Write-Output (Join-Path $toolOutput 'OrwellZhBuild.dll')
Write-Output (Join-Path $runtimeOutput 'OrwellZH.Runtime.dll')
