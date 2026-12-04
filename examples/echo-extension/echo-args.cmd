@echo off
rem Workspace sample tool: prints each argument on its own line, then the P4 environment it was given.
:next
if "%~1"=="" goto done
echo arg: %~1
shift
goto next
:done
echo P4PORT=%P4PORT%
echo P4USER=%P4USER%
echo P4CLIENT=%P4CLIENT%
