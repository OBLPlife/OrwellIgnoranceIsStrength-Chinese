param([string]$BuildDirectory = (Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$originalFolder = Join-Path $projectRoot 'steam-original/Ignorance_Data/Managed'
$original = Join-Path $originalFolder 'Assembly-CSharp.dll'
$translations = Join-Path $projectRoot 'translations'
$runtime = Join-Path $BuildDirectory 'runtime'
$helper = Join-Path $runtime 'OrwellZH.Runtime.dll'
$tool = Join-Path $BuildDirectory 'tool/OrwellZhBuild.dll'
$test = Join-Path $BuildDirectory 'verified'
[void][IO.Directory]::CreateDirectory($test)
$table = Join-Path $translations 'managed.json'
dotnet $tool check $original $table $helper
if ($LASTEXITCODE -ne 0) { throw '原件预检失败。' }
dotnet $tool patch $original $table (Join-Path $test 'Assembly-CSharp.dll') $helper
if ($LASTEXITCODE -ne 0) { throw '合并后读回失败。' }
$captions = Join-Path $test 'captions.tsv'
dotnet $tool captions (Join-Path $translations 'captions.json') $captions
if ($LASTEXITCODE -ne 0) { throw '字幕时序不合法。' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$runner = Join-Path $test 'RuntimeChecks.exe'
& $compiler /nologo /utf8output /codepage:65001 /optimize+ ('/out:' + $runner) ('/reference:' + $helper) ('/reference:' + $original) ('/reference:' + (Join-Path $originalFolder 'UnityEngine.dll')) ('/reference:' + (Join-Path $originalFolder 'UnityEngine.UI.dll')) (Join-Path $PSScriptRoot 'RuntimeChecks.cs')
if ($LASTEXITCODE -ne 0) { throw '离线用例编译失败。' }
& $runner $originalFolder $runtime $captions
if ($LASTEXITCODE -ne 0) { throw '离线回归失败。' }
