@echo off
rem Build EcoMiniShortCut.exe (Native AOT, one file, no .NET needed). Needs VS Build Tools (C++ x64); vswhere is in the VS Installer folder.
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
dotnet publish "%~dp0src\EcoMiniShortCut" -c Release -o "%~dp0publish"
