@echo off
setlocal
cd /d "%~dp0"

set "CSC="
if exist "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not defined CSC if exist "%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not defined CSC (
    echo [ERREUR] Compilateur C# introuvable.
    exit /b 1
)

if not exist bin mkdir bin

set "ICON_OPT="
set "RES_OPT="
set "MANIFEST_OPT="

if exist "assets\SKeeper.ico" (
    set "ICON_OPT=/win32icon:assets\SKeeper.ico"
    set "RES_OPT=/resource:assets\SKeeper.ico,SKeeper.icon.ico"
    echo [INFO] Utilisation de assets\SKeeper.ico pour l'executable et les fenetres.
) else (
    echo [AVERTISSEMENT] assets\SKeeper.ico introuvable : icone generique.
)

if exist "assets\app.manifest" (
    set "MANIFEST_OPT=/win32manifest:assets\app.manifest"
) else (
    echo [AVERTISSEMENT] assets\app.manifest introuvable : DPI et version de Windows non declares.
)

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 %MANIFEST_OPT% %ICON_OPT% %RES_OPT% /out:bin\SKeeper.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs

if errorlevel 1 (
    echo [ERREUR] Echec de la compilation.
    exit /b 1
)

echo [OK] bin\SKeeper.exe compile avec succes.
endlocal
