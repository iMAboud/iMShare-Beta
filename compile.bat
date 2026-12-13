@echo off
setlocal

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    set "CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)

if not exist "%CSC%" (
    echo [ERROR] Visual C# Compiler ^(csc.exe^) not found.
    pause
    exit /b 1
)

echo Compiling iMShare.exe...

(
echo /target:winexe
echo /out:iMShare.exe
echo /win32icon:imshare.ico
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_64\PresentationCore\v4.0_4.0.0.0__31bf3856ad364e35\PresentationCore.dll"
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\PresentationFramework\v4.0_4.0.0.0__31bf3856ad364e35\PresentationFramework.dll"
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll"
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll"
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.IO.Compression\v4.0_4.0.0.0__b77a5c561934e089\System.IO.Compression.dll"
echo /r:"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.IO.Compression.FileSystem\v4.0_4.0.0.0__b77a5c561934e089\System.IO.Compression.FileSystem.dll"
echo iMShare.cs
if exist "BuildInfo.cs" echo BuildInfo.cs
) > "%TEMP%\imshare_build.rsp"

"%CSC%" @"%TEMP%\imshare_build.rsp"
set "BUILD_STATUS=%ERRORLEVEL%"
if exist "%TEMP%\imshare_build.rsp" del "%TEMP%\imshare_build.rsp"

if %BUILD_STATUS% equ 0 (
    echo [SUCCESS] iMShare.exe compiled successfully.
) else (
    echo [FAILED] Compilation failed with error code %BUILD_STATUS%.
)

exit /b %BUILD_STATUS%
