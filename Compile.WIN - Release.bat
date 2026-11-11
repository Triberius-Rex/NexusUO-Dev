@SET CURPATH=%~dp0

@SET EXENAME=TrueUO

@TITLE: %EXENAME% - https://nexusuo.dev

::##########

@ECHO:
@ECHO: Compile %EXENAME% for Windows
@ECHO:

@PAUSE

dotnet build -c Release

@ECHO:
@ECHO: Done!
@ECHO:

@PAUSE

@CLS

::##########

@ECHO OFF

"%CURPATH%%EXENAME%.exe"

