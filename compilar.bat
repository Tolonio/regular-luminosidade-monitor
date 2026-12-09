@echo off
REM Compila o Brilho.exe com o compilador C# que ja vem no Windows (.NET Framework 4)
REM e cria atalhos no Menu Iniciar e na Area de Trabalho.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
taskkill /im Brilho.exe /f >nul 2>&1
"%CSC%" /nologo /target:winexe /optimize /win32icon:brilho.ico /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:Brilho.exe Brilho.cs > build_log.txt 2>&1
if errorlevel 1 (
  echo ERRO_COMPILACAO>> build_log.txt
  type build_log.txt
  pause
  exit /b 1
)
echo COMPILOU_OK>> build_log.txt
powershell -NoProfile -ExecutionPolicy Bypass -Command "$s=New-Object -ComObject WScript.Shell; foreach($p in @([Environment]::GetFolderPath('Programs'),[Environment]::GetFolderPath('Desktop'))){ $l=$s.CreateShortcut((Join-Path $p 'Brilho.lnk')); $l.TargetPath='%~dp0Brilho.exe'; $l.WorkingDirectory='%~dp0'; $l.IconLocation='%~dp0Brilho.exe,0'; $l.Save() }" >> build_log.txt 2>&1
echo ATALHOS_OK>> build_log.txt
start "" "%~dp0Brilho.exe"
