@SET CURPATH=%~dp0

@SET EXENAME=TrueUO

@TITLE: %EXENAME% - https://nexusUO.dev

::##########

@ECHO:
@ECHO: Compile %EXENAME% for Windows
@ECHO:

@PAUSE

dotnet build -c Debug

@ECHO:
@ECHO: Done!
@ECHO:

@PAUSE

@CLS

::##########

@ECHO OFF

"%CURPATH%%EXENAME%.exe"

