@echo off
setlocal
if "%~1"=="" (
  "%~dp0RunicArtifex.Translations.Editor.exe" edit "%CD%"
) else (
  "%~dp0RunicArtifex.Translations.Editor.exe" %*
)
exit /b %ERRORLEVEL%
