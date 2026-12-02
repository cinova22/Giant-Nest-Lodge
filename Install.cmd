@echo off
setlocal EnableExtensions DisableDelayedExpansion
title Giant Nest Lodge - build and install
set "SOURCE=%~dp0"
set "GAME=%~1"
if defined GAME goto checkGame
for %%D in ("%SOURCE%..") do set "GAME=%%~fD"
if exist "%GAME%\Fall of Avalon_Data\Managed\TG.Main.dll" goto checkGame
set "GAME=%SOURCE%"
if exist "%GAME%\Fall of Avalon_Data\Managed\TG.Main.dll" goto checkGame
echo Extract the GiantNestLodge folder next to Fall of Avalon.exe,
echo then open Install.cmd inside GiantNestLodge.
echo You can also drag the game directory onto this script.
goto failed

:checkGame
set "MANAGED=%GAME%\Fall of Avalon_Data\Managed"
set "CORE=%GAME%\BepInEx\core"
set "DEST=%GAME%\BepInEx\plugins"
if exist "%DEST%\GiantNestLodge\GiantNestLodge.dll" (
  if exist "%DEST%\GiantNestLodge.dll" (
    echo Two copies of GiantNestLodge.dll exist in BepInEx plugins. Keep one before upgrading.
    goto failed
  )
  set "DEST=%GAME%\BepInEx\plugins\GiantNestLodge"
)
if not exist "%MANAGED%\TG.Main.dll" goto wrongGame
if not exist "%MANAGED%\netstandard.dll" goto wrongGame
if not exist "%MANAGED%\mscorlib.dll" goto wrongGame
if not exist "%CORE%\BepInEx.dll" goto wrongGame
if not exist "%CORE%\0Harmony.dll" goto wrongGame
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "ROSLYN="
set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if exist "%DOTNET%" for /d %%D in ("%ProgramFiles%\dotnet\sdk\*") do if exist "%%~fD\Roslyn\bincore\csc.dll" set "ROSLYN=%%~fD\Roslyn\bincore\csc.dll"
if not defined ROSLYN if not exist "%CSC%" (
  echo Could not find a C# compiler in Windows .NET Framework or the .NET SDK.
  goto failed
)
set "STAGE=%TEMP%\GiantNestBuild-%RANDOM%-%RANDOM%"
if exist "%STAGE%" goto failed
mkdir "%STAGE%" || goto failed
set "RSP=%STAGE%\compile.rsp"
> "%RSP%" echo /nologo
>> "%RSP%" echo /target:library
>> "%RSP%" echo /nostdlib+
>> "%RSP%" echo /optimize+

rem Read assembly names without loading or executing game code. Some Unity installations
rem put native DLLs or duplicate facades alongside the managed references.
powershell.exe -NoLogo -NoProfile -Command "$seen=@{}; $refs=@(); $coreFiles='BepInEx.dll','0Harmony.dll','Mono.Cecil.dll','MonoMod.Utils.dll','MonoMod.RuntimeDetour.dll'; $files=@($coreFiles | ForEach-Object { Get-Item -LiteralPath (Join-Path $env:CORE $_) -ErrorAction SilentlyContinue }) + @(Get-ChildItem -LiteralPath $env:MANAGED -Filter '*.dll'); foreach($f in $files){try{$n=[Reflection.AssemblyName]::GetAssemblyName($f.FullName).Name}catch{continue}; if(!$seen.ContainsKey($n)){$seen[$n]=$true; $refs+='/reference:'+[char]34+$f.FullName+[char]34}}; if(!$seen.ContainsKey('TG.Main') -or !$seen.ContainsKey('BepInEx')){exit 1}; $q=[char]34; $refs+=('/resource:'+$q+(Join-Path $env:SOURCE 'src\NativeIndex.tsv')+$q+',GiantNest.NativeIndex'); $refs+=('/resource:'+$q+(Join-Path $env:SOURCE 'src\FurnishedLayout.json')+$q+',GiantNest.FurnishedLayout'); $refs+=('/out:'+$q+(Join-Path $env:STAGE 'GiantNestLodge.dll')+$q); foreach($n in 'LodgePlugin','LodgeScene','LodgeBuilder','LodgeUse','NativeArt','NativeFurniture','LodgeServices','AssetSurvey','LodgeRendering','LodgeInput','LocationPose','LayoutFile','LodgeEditor','LodgeAsset','LodgeFinishes','LodgePanel','LodgeTextures','LodgeArrival','NativeGeometry','NativeLibrary','LodgeWindows','LodgeBrowser','LodgePicking','MeshWorkshop','LodgeGroups','LodgeHierarchy','LodgeCollision','NativeDependencies','LodgeCoverage'){$f=Get-Item -ErrorAction Stop -LiteralPath (Join-Path $env:SOURCE ('src\'+$n+'.cs')); $refs+=([string]$q+$f.FullName+$q)}; [IO.File]::WriteAllLines((Join-Path $env:STAGE 'refs.rsp'),[string[]]$refs,(New-Object Text.UTF8Encoding($true)))"
if errorlevel 1 goto failed
echo Building Giant Nest Lodge source 1.0.0 against the Mono files in "%GAME%" ...
if defined ROSLYN goto compileWithSdk
"%CSC%" /noconfig @"%STAGE%\refs.rsp" @"%RSP%" > "%STAGE%\build.log" 2>&1
goto compilerFinished
:compileWithSdk
"%DOTNET%" "%ROSLYN%" /noconfig @"%STAGE%\refs.rsp" @"%RSP%" > "%STAGE%\build.log" 2>&1
:compilerFinished
set "BUILDRESULT=%ERRORLEVEL%"
type "%STAGE%\build.log"
if not "%BUILDRESULT%"=="0" goto buildError
if not exist "%STAGE%\GiantNestLodge.dll" goto buildError
powershell.exe -NoLogo -NoProfile -Command "$ErrorActionPreference='Stop'; $asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $env:STAGE 'GiantNestLodge.dll'))); if($asm.GetName().Version.ToString() -ne '1.0.0.0' -or $asm.GetName().Name -ne 'GiantNestLodge'){exit 1}; foreach($pair in @{'GiantNest.NativeIndex'='NativeIndex.tsv';'GiantNest.FurnishedLayout'='FurnishedLayout.json'}.GetEnumerator()){$stream=$asm.GetManifestResourceStream($pair.Key); if(!$stream){throw ('Missing resource '+$pair.Key)}; $hash=[Security.Cryptography.SHA256]::Create(); $disk=[IO.File]::OpenRead((Join-Path $env:SOURCE ('src\'+$pair.Value))); try{if([Convert]::ToBase64String($hash.ComputeHash($stream)) -ne [Convert]::ToBase64String($hash.ComputeHash($disk))){throw ('Embedded bytes differ for '+$pair.Key)}}finally{$disk.Dispose();$stream.Dispose();$hash.Dispose()}}; if(@($asm.GetReferencedAssemblies() | Where-Object {$_.Name -match 'UnityExplorer|UniverseLib'}).Count){throw 'Unexpected editor dependency'}; Write-Output 'Verified DLL, embedded layout and native index.'"
if errorlevel 1 goto failed
if not exist "%DEST%" mkdir "%DEST%"
if not exist "%DEST%" goto failed
set "PENDING=%DEST%\GiantNestLodge-%RANDOM%-%RANDOM%.tmp"
copy /y "%STAGE%\GiantNestLodge.dll" "%PENDING%" >nul || goto failed
if not exist "%DEST%\GiantNestLodge.dll" goto installStaged
set "OLDDLL=%DEST%\GiantNestLodge-%RANDOM%-%RANDOM%.dll.bak"
if exist "%OLDDLL%" goto failed
copy /b "%DEST%\GiantNestLodge.dll" "%OLDDLL%" >nul || goto failed
echo Previous DLL saved as "%OLDDLL%".
:installStaged
move /y "%PENDING%" "%DEST%\GiantNestLodge.dll" >nul || goto failed
powershell.exe -NoProfile -Command "Write-Output ('Installed GiantNestLodge.dll version ' + [Reflection.AssemblyName]::GetAssemblyName((Join-Path $env:DEST 'GiantNestLodge.dll')).Version.ToString())"
echo Start the game, visit Giant Nest and use the normal Interact action (default E) facing the door.
del "%RSP%" "%STAGE%\refs.rsp" "%STAGE%\build.log" "%STAGE%\GiantNestLodge.dll"
rmdir "%STAGE%"
pause
exit /b 0

:wrongGame
echo Could not find the Steam Mono game assemblies and BepInEx 5 in "%GAME%".
goto failed

:buildError
echo Build failed. Compiler output is in "%STAGE%\build.log".
echo Send that log if the compiler reports an error.
:failed
pause
exit /b 1
