@echo off
rem SPDX-License-Identifier: GPL-3.0-only
rem Copyright (C) 2026 Display Preset Manager contributors
setlocal
cd /d "%~dp0"
set "Compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%Compiler%" set "Compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%Compiler%" (
	echo The .NET Framework C# compiler was not found. Use Windows 10/11 with .NET Framework 4.8.
	pause
	exit /b 1
)
"%Compiler%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /win32manifest:Source\app.manifest /win32icon:Source\Assets\DisplayPresetManager.ico /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /out:DisplayPresetManager.exe Source\Program.cs Source\Configuration.cs Source\Native.cs Source\Ramp.cs Source\DisplaySession.cs Source\Hotkeys.cs Source\Appearance.cs Source\Dialogs.cs Source\LegacyRivaTuner.cs Source\RivaTunerBackup.cs Source\MainForm.cs
if errorlevel 1 (
	echo Build failed. Review the compiler output above.
	pause
	exit /b 1
)
echo Build successful: "%~dp0DisplayPresetManager.exe"
echo The unsigned executable was not launched.
pause
exit /b 0
