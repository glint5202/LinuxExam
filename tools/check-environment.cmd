@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem Keep this file UTF-8 without a BOM and use CRLF line endings.
rem CMD can misread offsets when executing multibyte lines, so keep the code ASCII.
rem The Chinese report strings live as UTF-8 data after all executable code.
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
@msg|title|LinuxExam 考前环境检查
@msg|scope|此处检查系统登记的运行时版本、所需文件和基础写入权限。
@msg|integrity|试卷完整性由 student.exe 自检。
@msg|ready|结果：基础条件通过。请打开 student.exe 完成考前自检。
@msg|fix_issues|结果：请先处理上方的项目，再重新运行检查。也可将此结果复制给教师。
@msg|pause|可用鼠标选中结果并按 Ctrl+C 复制。按任意键关闭窗口。
@msg|windows_pass_0|[通过] 
@msg|windows_pass_1| x64，内部版本 
@msg|windows_pass_2|。
@msg|arm_0|[待处理] 检测到 
@msg|arm_1| ARM64。本包支持 Intel 或 AMD x64。请使用符合要求的电脑。
@msg|arch_unsupported_0|[待处理] 检测到 
@msg|arch_unsupported_1| 
@msg|arch_unsupported_2|。请使用 Windows 10 或 11 x64 电脑。
@msg|windows_unsupported|[待处理] 无法确认 Windows 10 或 11 桌面版。请使用 Windows 10 或 11 x64 电脑。
@msg|framework_old_0|[待处理] .NET Framework 版本低于 4.8，Release=
@msg|framework_old_1|。请联系教师或机房管理员安装 Microsoft .NET Framework 4.8 或更高的 4.x 版本。
@msg|framework_pass_0|[通过] 已登记 .NET Framework 4.8 或更新版本，Release=
@msg|framework_pass_1|，且找到所需的 CLR 文件。
@msg|framework_missing|[待处理] 无法从系统注册表确认运行时版本。请联系教师或机房管理员安装或修复 Microsoft .NET Framework 4.8 或更高的 4.x 版本。
@msg|framework_damaged|[待处理] 已登记 .NET Framework 运行时，CLR 所需文件缺失或为空。请联系教师或机房管理员修复 Microsoft .NET Framework 4.8 或更高的 4.x 版本。
@msg|file_pass_0|[通过] 已找到 
@msg|file_pass_1|。
@msg|file_missing_0|[待处理] 缺少有效的 
@msg|file_missing_1| 文件。请将教师提供的 ZIP 完整解压到同一目录。
@msg|root_error|[待处理] 解压目录写入测试失败。请重新解压到自己有写入权限的本地目录。
@msg|root_pass|[通过] 解压目录写入测试通过。
@msg|data_and_submitted_create|[通过] data 和 data\submitted 将在作答和交卷时创建。
@msg|data_conflict|[待处理] data 被同名文件占用。请保留原有文件，使用新解压的考试目录。
@msg|data_error|[待处理] data 写入测试失败。请联系教师处理现有的考试目录。
@msg|data_pass|[通过] data 写入测试通过。
@msg|submitted_create|[通过] data\submitted 将在交卷时创建。
@msg|submitted_conflict|[待处理] data\submitted 被同名文件占用。请联系教师处理现有的考试目录。
@msg|submitted_error|[待处理] data\submitted 写入测试失败。请联系教师处理现有的考试目录。
@msg|submitted_pass|[通过] data\submitted 写入测试通过。
@msg|cleanup_error|[待处理] 未能清理测试目录 .linuxexam-check-*。请联系教师。
