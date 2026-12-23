; Vyron per-user installer (Inno Setup 6).
; Build with scripts\package-installer.ps1 (publishes first, then runs ISCC once per architecture).
; No administrator rights are required; the app installs to %LOCALAPPDATA%\Programs\Vyron.
; The AI model is not bundled: onboarding downloads it and verifies its SHA-256.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#if Arch == "arm64"
  #define ArchAllowed "arm64"
#else
  ; x64 also installs on ARM64 PCs (runs under emulation); the arm64 build is native there.
  #define ArchAllowed "x64compatible"
#endif
#define AppName "Vyron"
#define AppExe "Vyron.exe"
#define AppPublisher "Subhamay Paul"
#define PublishDir "..\artifacts\publish\win-" + Arch

[Setup]
; Keep AppId constant across versions so upgrades replace the existing install.
AppId={{6E0F2B41-8C1D-4F7A-9B52-3D7C1E5A9F10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=Copyright (c) 2026 {#AppPublisher}
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchAllowed}
MinVersion=10.0.19041
OutputDir=..\artifacts\installer
; No version in the file name: README links to releases/latest/download/<name> must keep working.
OutputBaseFilename=Vyron-Setup-{#Arch}
SetupIconFile=..\src\Vyron.Desktop\Assets\Vyron.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto
#ifdef Sign
SignTool=vyronsign
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "hindi"; MessagesFile: "Languages\Hindi.islu"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"

[CustomMessages]
; Vyron UI language matching the installer language (empty = follow Windows).
english.LanguageTag=
hindi.LanguageTag=hi
spanish.LanguageTag=es
german.LanguageTag=de
french.LanguageTag=fr
brazilianportuguese.LanguageTag=pt-BR
japanese.LanguageTag=ja
chinesesimplified.LanguageTag=zh-Hans
english.DeleteDataPrompt=Also delete Vyron data (downloaded AI models, history, settings and logs) in %1?
hindi.DeleteDataPrompt=क्या %1 में मौजूद Vyron का डेटा (डाउनलोड किए गए AI मॉडल, इतिहास, सेटिंग्स और लॉग) भी हटाना है?
spanish.DeleteDataPrompt=¿Eliminar también los datos de Vyron (modelos de IA descargados, historial, configuración y registros) en %1?
german.DeleteDataPrompt=Auch die Vyron-Daten (heruntergeladene KI-Modelle, Verlauf, Einstellungen und Protokolle) in %1 löschen?
french.DeleteDataPrompt=Supprimer également les données de Vyron (modèles d'IA téléchargés, historique, paramètres et journaux) dans %1 ?
brazilianportuguese.DeleteDataPrompt=Excluir também os dados do Vyron (modelos de IA baixados, histórico, configurações e logs) em %1?
japanese.DeleteDataPrompt=%1 にある Vyron のデータ (ダウンロードした AI モデル、履歴、設定、ログ) も削除しますか?
chinesesimplified.DeleteDataPrompt=是否同时删除 %1 中的 Vyron 数据（已下载的 AI 模型、历史记录、设置和日志）？

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "StopVyron"

[Registry]
; Remove the optional "launch at sign-in" entry the app may have created.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: uninsdeletevalue dontcreatekey

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  Tag, DataDir, LanguageFile: string;
begin
  if CurStep = ssPostInstall then
  begin
    Tag := CustomMessage('LanguageTag');
    DataDir := ExpandConstant('{localappdata}\Vyron');
    LanguageFile := DataDir + '\language';
    // Only on first install; never override a language chosen later in Vyron's settings.
    if (Tag <> '') and not FileExists(LanguageFile) then
    begin
      ForceDirectories(DataDir);
      SaveStringToFile(LanguageFile, Tag, False);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\Vyron');
    if DirExists(DataDir) and not UninstallSilent then
    begin
      if MsgBox(FmtMessage(CustomMessage('DeleteDataPrompt'), [DataDir]),
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
