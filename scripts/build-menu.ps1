# Builds the component that puts "Open in SessionDeck" in the first context menu of Windows 11.
# Needs the C++ tools of Visual Studio. Without it, the application uses the classic menu.
param([string]$Out = "$PSScriptRoot\..\publish")
$ErrorActionPreference = 'Stop'
$source = Resolve-Path "$PSScriptRoot\..\src\SessionDeck.Menu"
$build = Join-Path $source 'obj'
New-Item -ItemType Directory -Force $build, $Out, "$Out\menu" | Out-Null
$Out = Resolve-Path $Out
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'The C++ tools of Visual Studio were not found.' }
# A script file avoids the quoting rules of cmd /c.
@"
@set PATH=%PATH%;%ProgramFiles(x86)%\Microsoft Visual Studio\Installer
@call "$vs\VC\Auxiliary\Build\vcvars64.bat" >nul
@cd /d "$build"
@cl /nologo /LD /O2 /MT /W4 /EHsc /std:c++17 /DUNICODE /D_UNICODE ..\menu.cpp /Fe:SessionDeckMenu.dll /link /DEF:..\menu.def runtimeobject.lib shlwapi.lib shell32.lib ole32.lib oleaut32.lib uuid.lib
"@ | Set-Content "$build\build.cmd" -Encoding ascii
& "$build\build.cmd"
if ($LASTEXITCODE) { throw "The build failed ($LASTEXITCODE)." }
Copy-Item "$build\SessionDeckMenu.dll" $Out -Force
Copy-Item "$source\package\*" "$Out\menu" -Force
