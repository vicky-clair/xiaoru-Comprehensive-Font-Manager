#define MyAppName "Xiaoru Comprehensive Font Manager"
#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif
#define MyAppPublisher "Xiaoru"
#define MyAppExeName "ZhiTi.App.exe"
#define CommonDir "..\dist\pkg-common"
#define ScOnlyDir "..\dist\pkg-sc-only"
#define FdOnlyDir "..\dist\pkg-fd-only"

[Setup]
AppId={{8E74A8B9-52F1-4D8C-A43E-91D7B23F8A10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\XiaoruComprehensiveFontManager
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=Xiaoru-Comprehensive-Font-Manager-Setup-{#MyAppVersion}-x64
SetupIconFile=..\src\ZhiTi.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "full"; Description: "完整安装（内置 .NET 10 独立运行时，无需额外环境，推荐）"
Name: "compact"; Description: "精简安装（复用本机已安装的 .NET 10 桌面运行时，体积更小）"
Name: "custom"; Description: "自定义安装"; Flags: iscustom

[Components]
Name: "core"; Description: "Xiaoru Comprehensive Font Manager 主程序、WinUI 3 运行时、命令行工具与组策略模板"; Types: full compact custom; Flags: fixed
Name: "runtime"; Description: "内置 .NET 10 独立运行时（Self-Contained，目标电脑未装 .NET 10 时请保持勾选）"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "addtopath"; Description: "将命令行工具 zhiti.exe 添加到用户 PATH 环境变量"; GroupDescription: "企业工具集成"

[Files]
; Always installed shared files (WinUI 3, Windows App SDK 1.8, Win2D, XBF/PRI, Assets, policy)
Source: "{#CommonDir}\*"; DestDir: "{app}"; Components: core; Flags: ignoreversion recursesubdirs createallsubdirs
; Installed when user selects bundled .NET 10 Self-Contained runtime
Source: "{#ScOnlyDir}\*"; DestDir: "{app}"; Components: runtime; Flags: ignoreversion recursesubdirs createallsubdirs
; Installed when user unchecks bundled runtime (Framework-Dependent mode using system .NET 10)
Source: "{#FdOnlyDir}\*"; DestDir: "{app}"; Components: not runtime; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\AppIcon.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\AppIcon.ico"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}"; Tasks: addtopath; Check: NeedsAddPath(ExpandConstant('{app}'))

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  DotNet10Detected: Boolean;

function HasDotNet10DesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
  SearchPath: string;
begin
  Result := False;
  SearchPath := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*');
  if FindFirst(SearchPath, FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

procedure InitializeWizard();
begin
  DotNet10Detected := HasDotNet10DesktopRuntime();
  if DotNet10Detected then
  begin
    WizardForm.SelectComponentsLabel.Caption :=
      '检测到本机已安装 .NET 10 桌面运行时。您可按需保留“内置 .NET 10 独立运行时”以完全离线独立运行，或取消勾选以节省磁盘空间：';
  end
  else
  begin
    WizardForm.SelectComponentsLabel.Caption :=
      '未检测到本机 .NET 10 桌面运行时，建议保持勾选“内置 .NET 10 独立运行时”以确保软件开箱即用：';
  end;
end;

function NeedsAddPath(Param: string): boolean;
var
  OrigPath: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', OrigPath) then
  begin
    Result := True;
    exit;
  end;
  Result := Pos(';' + UpperCase(Param) + ';', ';' + UpperCase(OrigPath) + ';') = 0;
end;

procedure RemovePathFromUserEnv(DirToRemove: string);
var
  OrigPath, UpperOrig, UpperTarget, NewPath: string;
  P: Integer;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', OrigPath) then
    exit;

  UpperOrig := ';' + UpperCase(OrigPath) + ';';
  UpperTarget := ';' + UpperCase(DirToRemove) + ';';
  P := Pos(UpperTarget, UpperOrig);
  if P = 0 then
    exit;

  NewPath := OrigPath;
  if P = 1 then
  begin
    Delete(NewPath, 1, Length(DirToRemove));
    if (Length(NewPath) > 0) and (NewPath[1] = ';') then
      Delete(NewPath, 1, 1);
  end
  else
  begin
    Delete(NewPath, P - 1, Length(DirToRemove) + 1);
  end;

  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', NewPath);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemovePathFromUserEnv(ExpandConstant('{app}'));
  end;
end;
