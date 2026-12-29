@echo off
rem Builds Scrubby and puts the finished app in dist\Scrubby (made new each time): Scrubby.exe, README.txt and the folder app.
rem tools and dist are in this folder or, for a git worktree, in a folder above it.
setlocal
set "SOURCE=%~dp0"
cd /d "%~dp0"
:up
if exist tools\dotnet\dotnet.exe goto found
if "%CD:~3%"=="" echo The folder tools\dotnet was not found. & exit /b 1
cd ..
goto up
:found
set "DOTNET_ROOT=%CD%\tools\dotnet"
set "PACKAGE=%CD%\dist\Scrubby"
rem Renaming fails while Scrubby runs from the folder, and removes nothing. Deleting straight away would take
rem every file Windows is not holding and leave a running Scrubby with half a folder.
if exist "%PACKAGE%.old" rmdir /s /q "%PACKAGE%.old"
if exist "%PACKAGE%" ren "%PACKAGE%" Scrubby.old
if exist "%PACKAGE%" echo Close Scrubby first: %PACKAGE% is in use. Nothing was changed. & exit /b 1
if exist "%PACKAGE%.old" rmdir /s /q "%PACKAGE%.old"
"%DOTNET_ROOT%\dotnet.exe" build "%SOURCE%app\FramePlayer.csproj" -t:Package -c Release -r win-x64 --self-contained true "-p:PackageDir=%PACKAGE%" "-p:PublishDir=%PACKAGE%\app\\" "-p:FFmpegDir=%CD%\tools\ffmpeg\bin"
if errorlevel 1 exit /b 1
echo Done: %PACKAGE%\Scrubby.exe
