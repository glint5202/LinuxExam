@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem Keep this file UTF-8 without a BOM and use CRLF line endings.
rem CMD can misread offsets when executing multibyte lines, so keep the code ASCII.
rem The report strings live as UTF-8 data after all executable code.
set "previous_codepage="
for /f "tokens=2 delims=:" %%C in ('"%SystemRoot%\System32\chcp.com"') do for /f %%P in ("%%C") do set "previous_codepage=%%P"
"%SystemRoot%\System32\chcp.com" 65001 >nul 2>&1
set "script_path=%~f0"
for /f "tokens=2,* delims=|" %%A in ('^<"%%script_path%%" "%SystemRoot%\System32\findstr.exe" /B /L /C:"@msg|"') do set "msg_%%A=%%B"
if not defined msg_title goto report_error

set "result=0"
set "base=%~dp0"
echo(%msg_title%
echo(
call :check_windows
call :check_framework
call :check_file student.exe
call :check_file student.exe.config
call :check_file exam.package
call :check_storage
echo(
echo(%msg_scope%
echo(%msg_integrity%
if "%result%"=="0" (
    echo(%msg_ready%
) else (
    echo(%msg_fix_issues%
)
if /i not "%~1"=="/batch" (
    echo(
    echo(%msg_pause%
    pause >nul
)
if defined previous_codepage "%SystemRoot%\System32\chcp.com" %previous_codepage% >nul 2>&1
exit /b %result%

:report_error
echo Unable to load the LinuxExam report text. Please extract the original ZIP again.
if /i not "%~1"=="/batch" pause
if defined previous_codepage "%SystemRoot%\System32\chcp.com" %previous_codepage% >nul 2>&1
exit /b 1

:check_windows
set "system_key=HKLM\SYSTEM\CurrentControlSet\Control"
set "version_key=HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion"
call :read_registry "%system_key%\Session Manager\Environment" PROCESSOR_ARCHITECTURE REG_SZ
set "native_arch=%registry_value%"
if not defined native_arch set "native_arch=%PROCESSOR_ARCHITECTURE%"
if not defined registry_value if defined PROCESSOR_ARCHITEW6432 set "native_arch=%PROCESSOR_ARCHITEW6432%"
set "registry_view=/reg:64"
set "framework_dir=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if /i "%native_arch%"=="x86" (
    set "registry_view=/reg:32"
    set "framework_dir=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
)
call :read_registry "%system_key%\ProductOptions" ProductType REG_SZ
set "product_type=%registry_value%"
call :read_registry "%version_key%" CurrentMajorVersionNumber REG_DWORD %registry_view%
set "major=%registry_value%"
call :read_registry "%version_key%" CurrentBuildNumber REG_SZ %registry_view%
set "build=%registry_value%"
if /i not "%product_type%"=="WinNT" goto unsupported_windows
if /i not "%major%"=="0xa" goto unsupported_windows
if not defined build goto unsupported_windows
if %build% LSS 10240 goto unsupported_windows
set "windows=Windows 10"
if %build% GEQ 22000 set "windows=Windows 11"
if /i "%native_arch%"=="AMD64" (
    echo(%msg_windows_pass_0%%windows%%msg_windows_pass_1%%build%%msg_windows_pass_2%
    exit /b
)
if /i "%native_arch%"=="ARM64" (
    echo(%msg_arm_0%%windows%%msg_arm_1%
) else (
    echo(%msg_arch_unsupported_0%%windows%%msg_arch_unsupported_1%%native_arch%%msg_arch_unsupported_2%
)
set "result=1"
exit /b

:unsupported_windows
echo(%msg_windows_unsupported%
set "result=1"
exit /b

:check_framework
call :read_registry "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" Release REG_DWORD %registry_view%
if not defined registry_value goto missing_framework
set /a "release=%registry_value%" >nul
if %release% LSS 528040 (
    echo(%msg_framework_old_0%%release%%msg_framework_old_1%
    set "result=1"
    exit /b
)
set "required=%framework_dir%\clr.dll"
call :is_nonempty_file
if errorlevel 1 goto damaged_framework
set "required=%framework_dir%\mscorlib.dll"
call :is_nonempty_file
if errorlevel 1 goto damaged_framework
echo(%msg_framework_pass_0%%release%%msg_framework_pass_1%
exit /b

:missing_framework
echo(%msg_framework_missing%
set "result=1"
exit /b

:damaged_framework
echo(%msg_framework_damaged%
set "result=1"
exit /b

:read_registry
set "registry_value="
for /f "tokens=1,2,3" %%A in ('call "%SystemRoot%\System32\reg.exe" query "%~1" /v "%~2" %~4 2^>nul') do (
    if /i "%%A"=="%~2" if /i "%%B"=="%~3" set "registry_value=%%C"
)
exit /b

:check_file
set "required=%base%%~1"
call :is_nonempty_file
if errorlevel 1 goto missing_file
echo(%msg_file_pass_0%%~1%msg_file_pass_1%
exit /b

:missing_file
echo(%msg_file_missing_0%%~1%msg_file_missing_1%
set "result=1"
exit /b

:is_nonempty_file
if not exist "%required%" exit /b 1
for %%A in ("%required%") do (
    set "file_attributes=%%~aA"
    if "%%~zA"=="0" exit /b 1
)
if /i "%file_attributes:~0,1%"=="d" exit /b 1
exit /b 0

:check_storage
set "probe_target=%base%."
call :probe_writable
if errorlevel 1 (
    echo(%msg_root_error%
    set "result=1"
) else (
    echo(%msg_root_pass%
)

set "data=%base%data"
if exist "%data%\" goto check_data
if exist "%data%" goto data_conflict
if "%probe_status%"=="0" echo(%msg_data_and_submitted_create%
exit /b

:data_conflict
echo(%msg_data_conflict%
set "result=1"
exit /b

:check_data
set "probe_target=%data%"
call :probe_writable
if errorlevel 1 (
    echo(%msg_data_error%
    set "result=1"
) else (
    echo(%msg_data_pass%
)

set "submitted=%data%\submitted"
if exist "%submitted%\" goto check_submitted
if exist "%submitted%" goto submitted_conflict
if "%probe_status%"=="0" echo(%msg_submitted_create%
exit /b

:submitted_conflict
echo(%msg_submitted_conflict%
set "result=1"
exit /b

:check_submitted
set "probe_target=%submitted%"
call :probe_writable
if errorlevel 1 (
    echo(%msg_submitted_error%
    set "result=1"
) else (
    echo(%msg_submitted_pass%
)
exit /b

:probe_writable
rem Claim a fresh private directory before writing and remove only this probe.
set "probe_status=1"
set "probe=%probe_target%\.linuxexam-check-%RANDOM%-%RANDOM%-%RANDOM%"
if exist "%probe%" exit /b 1
md "%probe%" >nul 2>&1 || exit /b 1
2>nul >"%probe%\write.tmp" echo LinuxExam
if exist "%probe%\write.tmp" (
    set "probe_status=0"
    del /q "%probe%\write.tmp" >nul 2>&1 || set "probe_status=1"
)
rd "%probe%" >nul 2>&1 || set "probe_status=1"
if "%probe_status%"=="1" if exist "%probe%\" echo(%msg_cleanup_error%
exit /b %probe_status%

rem Localized report data. FORMAT: @msg|id|text.
@msg|title|LinuxExam pre-exam environment check
@msg|scope|Checks the installed runtime, required files and basic write permissions.
@msg|integrity|student.exe checks the integrity of the exam package.
@msg|ready|Basic checks passed. Open student.exe to complete the pre-exam check.
@msg|fix_issues|Resolve the issues above, then run this check again. You can copy the results for your teacher.
@msg|pause|Select the results and press Ctrl+C to copy. Press any key to close.
@msg|windows_pass_0|[PASS] 
@msg|windows_pass_1| x64, build 
@msg|windows_pass_2|.
@msg|arm_0|[CHECK] Detected 
@msg|arm_1| ARM64. This package requires Intel or AMD x64 Windows.
@msg|arch_unsupported_0|[CHECK] Detected 
@msg|arch_unsupported_1| 
@msg|arch_unsupported_2|. Use a Windows 10 or 11 x64 computer.
@msg|windows_unsupported|[CHECK] Could not confirm Windows 10 or 11 desktop edition. Use a supported computer.
@msg|framework_old_0|[CHECK] .NET Framework is older than 4.8. Release=
@msg|framework_old_1|. Ask your teacher or IT administrator to install .NET Framework 4.8 or a later 4.x release.
@msg|framework_pass_0|[PASS] .NET Framework 4.8 or later registered. Release=
@msg|framework_pass_1|. Required CLR files found.
@msg|framework_missing|[CHECK] Runtime not found in the registry. Ask your teacher or IT administrator to install or repair .NET Framework 4.8 or a later 4.x release.
@msg|framework_damaged|[CHECK] The runtime is registered but CLR files are missing or empty. Ask your teacher or IT administrator to repair .NET Framework 4.8 or a later 4.x release.
@msg|file_pass_0|[PASS] Found 
@msg|file_pass_1|.
@msg|file_missing_0|[CHECK] Missing or invalid 
@msg|file_missing_1| file. Extract the complete student ZIP to one directory.
@msg|root_error|[CHECK] Write test failed. Extract the ZIP to a writable local directory.
@msg|root_pass|[PASS] Extracted directory is writable.
@msg|data_and_submitted_create|[PASS] data and data\submitted will be created during the exam and at submission.
@msg|data_conflict|[CHECK] A file occupies the data path. Keep your existing files and extract to a new exam directory.
@msg|data_error|[CHECK] Cannot write to data. Ask your teacher for help with the existing exam directory.
@msg|data_pass|[PASS] data is writable.
@msg|submitted_create|[PASS] data\submitted will be created on submission.
@msg|submitted_conflict|[CHECK] A file occupies data\submitted. Ask your teacher for help with the existing exam directory.
@msg|submitted_error|[CHECK] Cannot write to data\submitted. Ask your teacher for help with the existing exam directory.
@msg|submitted_pass|[PASS] data\submitted is writable.
@msg|cleanup_error|[CHECK] Could not remove the test directory .linuxexam-check-*. Contact your teacher.
