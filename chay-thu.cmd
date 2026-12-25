@echo off
setlocal
set "DOTNET_ROOT=D:\PMshield-dotnet-sdk"
set "ROOT=%~dp0"
set "APP=%ROOT%src\PMshield.App\bin\Release\net8.0-windows\PMshield.dll"

"%DOTNET_ROOT%\dotnet.exe" build "%ROOT%PMshield.sln" -c Release --nologo -v:minimal
if errorlevel 1 (
  echo Build that bai. Neu PMshield dang mo, hay dong ung dung truoc khi thu lai.
  pause
  exit /b 1
)

"%DOTNET_ROOT%\dotnet.exe" "%APP%" %*
if errorlevel 1 (
  echo Khong mo duoc PMshield. Xem loi phia tren.
  pause
  exit /b 1
)
endlocal
