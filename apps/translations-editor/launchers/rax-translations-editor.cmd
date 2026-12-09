@echo off
setlocal
if "%~1"=="" (
  "%~dp0Rax.Translations.Editor.exe" edit "%CD%"
) else (
  "%~dp0Rax.Translations.Editor.exe" %*
)
exit /b %ERRORLEVEL%
