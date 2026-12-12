; 손글 설치 프로그램 (Inno Setup 6)
; scripts\package.ps1이 /DAppVersion=<버전> /DSourceDir=<publish 폴더> /DOutputDir=<artifacts>로 컴파일한다.
; 시험 설치용으로 /DKeepLegacyEntry를 주면 예전 스크립트 설치 항목을 지우지 않는다.
; 현재 사용자에게 설치하므로 관리자 권한이 필요 없다. 학생 데이터(%LOCALAPPDATA%\Songeul, 문서\Songeul, 예전 이름 OcrMasterpiece 폴더)는
; 설치·제거 모두 건드리지 않는다.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #error SourceDir를 지정하세요 (dotnet publish 결과 폴더).
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "손글"
#define AppExe "Songeul.exe"

[Setup]
AppId={{6D1B4C55-2F0E-4E7B-9C41-0C7A3E5B9F21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=두리쌤
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} 설치
; AppId가 같아 예전 이름(OCR Masterpiece)으로 설치한 PC는 그 폴더에 그대로 덮어 업그레이드된다.
; 압축(zip)으로만 설치한 PC도 기본 위치에 있으면 그 폴더를 이어 쓴다.
DefaultDirName={code:DefaultDir}
DisableDirPage=yes
DefaultGroupName={#AppName}
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=Songeul-{#AppVersion}-Setup
SetupIconFile=..\src\Songeul.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕 화면에 바로 가기 만들기"; GroupDescription: "바로 가기:"

[InstallDelete]
; 예전 압축(zip) 배포의 설치 스크립트가 남아 있으면 지운다.
Type: files; Name: "{app}\install.ps1"
Type: files; Name: "{app}\uninstall.ps1"
Type: files; Name: "{app}\설치.cmd"
Type: files; Name: "{app}\제거.cmd"
; 예전 이름의 실행 파일·라이브러리
Type: files; Name: "{app}\OcrMasterpiece.*"
; 예전 학생 조회 배포 도구(이제 앱 9단계의 [코드 복사]로 설정한다). 교사가 만든 .clasp.json은 남긴다.
Type: files; Name: "{app}\학생조회-배포.cmd"
Type: files; Name: "{app}\deploy-gas.ps1"
Type: files; Name: "{app}\gas\Logic.js"
Type: files; Name: "{app}\gas\Main.js"
Type: files; Name: "{app}\gas\appsscript.json"
Type: files; Name: "{app}\gas\.claspignore"
Type: dirifempty; Name: "{app}\gas"
#ifndef KeepLegacyEntry
; 예전 이름의 바로 가기(실행 파일 이름이 바뀌어 더는 열리지 않는다). 다른 폴더의 예전 설치를 가리키면 그대로 둔다.
Type: files; Name: "{userprograms}\OCR Masterpiece\OCR Masterpiece.lnk"; Check: PointsToApp('{userprograms}\OCR Masterpiece\OCR Masterpiece.lnk')
Type: files; Name: "{userprograms}\OCR Masterpiece\사용 안내.lnk"; Check: PointsToApp('{userprograms}\OCR Masterpiece\사용 안내.lnk')
Type: files; Name: "{userprograms}\OCR Masterpiece\OCR Masterpiece 제거.lnk"; Check: PointsToApp('{userprograms}\OCR Masterpiece\OCR Masterpiece 제거.lnk')
Type: dirifempty; Name: "{userprograms}\OCR Masterpiece"
Type: files; Name: "{userprograms}\OCR Masterpiece.lnk"; Check: PointsToApp('{userprograms}\OCR Masterpiece.lnk')
Type: files; Name: "{userdesktop}\OCR Masterpiece.lnk"; Check: PointsToApp('{userdesktop}\OCR Masterpiece.lnk')
#endif

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{group}\사용 안내"; Filename: "{app}\사용 안내.md"
Name: "{group}\{#AppName} 제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Code]
const
  LegacyKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OcrMasterpiece';

function SamePath(A, B: String): Boolean;
begin
  // .\ ..\ 같은 표기를 풀어 같은 폴더면 같다고 본다.
  Result := CompareText(RemoveBackslashUnlessRoot(ExpandFileName(A)), RemoveBackslashUnlessRoot(ExpandFileName(B))) = 0;
end;

function DefaultDir(Param: String): String;
var
  Location, Old: String;
begin
  Old := ExpandConstant('{localappdata}\Programs\OCR Masterpiece');
  Result := ExpandConstant('{localappdata}\Programs\Songeul');
  if RegQueryStringValue(HKCU, LegacyKey, 'InstallLocation', Location) and SamePath(Location, Old)
     and FileExists(AddBackslash(Old) + 'OcrMasterpiece.exe') then
    Result := Old;
end;

// 예전 스크립트 설치가 남긴 ‘앱 및 기능’ 항목:
// - 이번에 덮어쓴 폴더에 있었으면 지운다.
// - 다른 폴더에 있었으면 남기되, 예전 uninstall.ps1은 위치와 상관없이 기본 폴더(= 새 설치)를 지우므로
//   제거 명령을 그 예전 폴더만 지우는 명령으로 바꾼다. 폴더가 절대 경로이고 그 안에 OcrMasterpiece.exe가
//   있을 때만 폴더를 지우고, 폴더가 실제로 없어진 뒤에만 이 항목을 지운다. 경로를 믿을 수 없으면 항목만 지운다.
function IsAbsoluteLocalPath(Path: String): Boolean;
begin
  Result := (Length(Path) >= 3) and (Path[2] = ':') and (Path[3] = '\');
end;

function PsQuote(Value: String): String;
begin
  Result := Value;
  StringChangeEx(Result, '''', '''''', True);
  Result := '''' + Result + '''';
end;

function LegacyUninstallCommand(Location: String): String;
var
  Folder, Key: String;
begin
  Folder := PsQuote(RemoveBackslashUnlessRoot(ExpandFileName(Location)));
  Key := PsQuote('HKCU:\' + LegacyKey);
  if IsAbsoluteLocalPath(Location) and (Length(RemoveBackslashUnlessRoot(ExpandFileName(Location))) > 3)
     and not SamePath(Location, ExpandConstant('{app}')) then
    Result := 'powershell -NoProfile -ExecutionPolicy Bypass -Command "' +
      'if (Test-Path -LiteralPath (Join-Path ' + Folder + ' ''OcrMasterpiece.exe'')) { Remove-Item -LiteralPath ' + Folder + ' -Recurse -Force }; ' +
      'if (-not (Test-Path -LiteralPath (Join-Path ' + Folder + ' ''OcrMasterpiece.exe''))) { Remove-Item -LiteralPath ' + Key + ' -Recurse -Force }"'
  else
    Result := 'powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item -LiteralPath ' + Key + ' -Recurse -Force"';
end;

// 바로 가기가 이번에 설치하는 폴더 안을 가리키는가.
function PointsToApp(Shortcut: String): Boolean;
var
  Shell, Link: Variant;
begin
  Result := False;
  Shortcut := ExpandConstant(Shortcut);
  if not FileExists(Shortcut) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Shortcut);
    Result := SamePath(ExtractFileDir(Link.TargetPath), ExpandConstant('{app}'));
  except
    Result := False;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Location: String;
begin
#ifndef KeepLegacyEntry
  if (CurStep = ssPostInstall) and RegQueryStringValue(HKCU, LegacyKey, 'InstallLocation', Location) then
  begin
    if SamePath(Location, ExpandConstant('{app}')) then
      RegDeleteKeyIncludingSubkeys(HKCU, LegacyKey)
    else
      RegWriteStringValue(HKCU, LegacyKey, 'UninstallString', LegacyUninstallCommand(Location));
  end;
#endif
end;

[Run]
Filename: "{app}\{#AppExe}"; Description: "손글 바로 실행"; Flags: nowait postinstall skipifsilent

[Messages]
korean.FinishedLabel=설치를 마쳤습니다. 바탕 화면이나 시작 메뉴의 [손글]로 실행하세요.%n%n학생 명단·스캔 사본은 이 PC에만 저장됩니다.
