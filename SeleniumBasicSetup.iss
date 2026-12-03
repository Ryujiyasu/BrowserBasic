; Installer of BrowserBasic (the driverless build), for the current user without administrator
; rights (PrivilegesRequired=lowest). Build it with tools\build-setup.ps1.
;
; Compared with the 2.0.9.0 installer:
;  - no drivers (chromedriver, edgedriver, IE, Opera, PhantomJS, Firefox) and no
;    Firefox add-on: Chrome and Edge are driven over the DevTools Protocol;
;  - the assembly needs .NET Framework 4.8 (registered with RuntimeVersion
;    v4.0.30319), so no *.exe.config is written next to cscript, wscript or
;    the Office programs, and no Office file-version patch is applied;
;  - no Internet Explorer settings are changed;
;  - an installed 2.0.9.0 of the same scope (this user, or all users) is
;    uninstalled first: both register the same CLSIDs, and its uninstaller
;    would remove this build's registration later on.
; The COM registration itself (SeleniumBasicSetup.pas, from
; tools\gen-registration.ps1) writes the same keys as 2.0.9.0's.

#ifndef BinDir
  #define BinDir ".\Selenium\bin\Release"
#endif
#define ASSEMBLY_PATH BinDir + "\Selenium.dll"
#define ASSEMBLY_VERSION GetVersionNumbersString(ASSEMBLY_PATH)

; The product name (decided 2026-12-04). It runs SeleniumBasic macros
; unchanged, but is not Selenium: the ProgIDs and the type library keep their
; Selenium names for compatibility, the product does not.
#ifndef AppLongName
  #define AppLongName "BrowserBasic"
#endif
#ifndef AppVersion
  #define AppVersion ASSEMBLY_VERSION
#endif
#define AppID "{{F1B845D3-D89F-483A-AD0B-9C486CB2BDA1}"
#define OriginalAppID "{{0277FC34-FD1B-4616-BB19-1FDB7381B291}"
#define AppPublisher "BrowserBasic contributors"
#define AppURL "https://github.com/Ryujiyasu/SeleniumBasic"
; The folder of 2.0.9.0, where macros and how-tos expect the files.
#define AppFolder "SeleniumBasic"
#ifndef OutputBaseName
  #define OutputBaseName "BrowserBasic-" + AppVersion
#endif

[Setup]
AppId={#AppID}
PrivilegesRequired=lowest
AppName={#AppLongName}
AppVersion={#AppVersion}
AppVerName={#AppLongName} {#AppVersion}
VersionInfoVersion={#ASSEMBLY_VERSION}
VersionInfoTextVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}
DisableDirPage=yes
DefaultDirName={code:GetRootDir}
UsePreviousAppDir=no
UsePreviousSetupType=yes
DefaultGroupName={#AppLongName}
DisableProgramGroupPage=yes
LicenseFile=.\LICENSE.txt
OutputDir=.
OutputBaseFilename={#OutputBaseName}
Compression=lzma2
SolidCompression=yes
DirExistsWarning=no
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
english.MsgNETFrameworkNotInstalled=Microsoft .NET Framework 4.8 was not found. It comes with Windows 10 1903 and later; on older systems install it from Microsoft first.
japanese.MsgNETFrameworkNotInstalled=Microsoft .NET Framework 4.8 が見つかりません。Windows 10 1903 以降には標準で入っています。それより前の Windows では、先に Microsoft から入手して入れてください。
english.MsgRegistryWriteFailure=Failed to register the library due to insufficient privileges.
japanese.MsgRegistryWriteFailure=権限が足りないため、ライブラリを登録できませんでした。
english.GroupHomePage=Project home page
japanese.GroupHomePage=プロジェクトのページ

[Components]
Name: "pkg_core"; Description: ".NET library and type libraries";              Types: full compact custom; Flags: fixed;
Name: "pkg_doc";  Description: "Templates and examples";                       Types: full compact custom;
Name: "pkg_cons"; Description: "Enhanced console runner for VBScript files";   Types: full compact custom;

[Files]
Source: "{#BinDir}\Selenium.dll";   DestDir: "{app}"; Flags: ignoreversion; Components: pkg_core;
Source: "{#BinDir}\Selenium.pdb";   DestDir: "{app}"; Flags: ignoreversion; Components: pkg_core;
Source: "{#BinDir}\Selenium.xml";   DestDir: "{app}"; Flags: ignoreversion; Components: pkg_core;
Source: "{#BinDir}\Selenium32.tlb"; DestDir: "{app}"; Flags: ignoreversion; Components: pkg_core;
Source: "{#BinDir}\Selenium64.tlb"; DestDir: "{app}"; Flags: ignoreversion; Components: pkg_core; Check: IsWin64;

Source: "LICENSE.txt";   DestDir: "{app}"; Flags: ignoreversion overwritereadonly; Attribs: readonly;
Source: "CHANGELOG.txt"; DestDir: "{app}"; Flags: ignoreversion overwritereadonly; Attribs: readonly;

Source: "VbsConsole\bin\Release\vbsc.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: pkg_cons;

;scripts, templates and examples (the Chrome and Edge ones: no driver ships for the others)
Source: "Scripts\RunCleaner.vbs";  DestDir: "{app}\Scripts"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_core;
Source: "Scripts\StartChrome.vbs"; DestDir: "{app}\Scripts"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_core;
Source: "Scripts\StartEdge.vbs";   DestDir: "{app}\Scripts"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_core;
Source: "Templates\*.vbs";         DestDir: "{app}\Templates"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_doc;
Source: "Templates\*.xltm";        DestDir: "{app}\Templates"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_doc; Check: HasNewExcel
Source: "Examples\VBScript\*(Chrome).vbs";  DestDir: "{app}\Examples\VBScript"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_doc;
Source: "Examples\VBScript\PageObject.vbs"; DestDir: "{app}\Examples\VBScript"; Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_doc;
Source: "Examples\Excel\*.xlsm";            DestDir: "{app}\Examples\Excel";    Flags: ignoreversion overwritereadonly; Attribs: readonly; Components: pkg_doc; Check: HasNewExcel

[Icons]
Name: "{group}\{cm:GroupHomePage}"; Filename: {#AppURL}; WorkingDir: "{app}";
Name: "{group}\Vbs Console";        Filename: "{app}\vbsc.exe"; Components: pkg_cons;
Name: "{group}\Examples";           Filename: "{app}\Examples";  Components: pkg_doc;
Name: "{group}\Templates";          Filename: "{app}\Templates"; Components: pkg_doc;
Name: "{group}\RunCleaner";         Filename: "{app}\Scripts\RunCleaner.vbs";
Name: "{group}\ChangeLog";          Filename: "{app}\CHANGELOG.txt";
Name: "{group}\Start Chrome";       Filename: "{app}\Scripts\StartChrome.vbs";
Name: "{group}\Start Edge";         Filename: "{app}\Scripts\StartEdge.vbs";
Name: "{group}\{cm:UninstallProgram,{#AppLongName}}"; Filename: "{uninstallexe}"

[Registry]
;File association for the console
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\vbsc.exe"; ValueType: string; ValueData: "{app}\vbsc.exe"; Flags: deletekey uninsdeletekey; Components: pkg_cons;

Root: HKCU; Subkey: "Software\Classes\VBSFile\Shell\Debug"; ValueType: string; ValueData: "Debug"; Flags: deletekey uninsdeletekey;
Root: HKCU; Subkey: "Software\Classes\VBSFile\Shell\Debug\Command"; ValueType: expandsz; ValueData: """%SystemRoot%\System32\wscript.exe"" //D //X ""%1"" %*"; Components: pkg_cons;

Root: HKCU; Subkey: "Software\Classes\VBSFile\shell\runas"; ValueType: string; ValueName: "HasLUAShield"; ValueData: ""; Flags: deletekey uninsdeletekey;
Root: HKCU; Subkey: "Software\Classes\VBSFile\shell\runas\Command"; ValueType: expandsz; ValueData: """%SystemRoot%\System32\wscript.exe"" ""%1"" %*";

Root: HKCU; Subkey: "Software\Classes\VBSFile\Shell\RunExt"; ValueType: string; ValueData: "Run VBScript"; Flags: deletekey uninsdeletekey; Components: pkg_cons;
Root: HKCU; Subkey: "Software\Classes\VBSFile\Shell\RunExt\Command"; ValueType: string; ValueData: """{app}\vbsc.exe"" -i ""%1"" %*"; Components: pkg_cons;

Root: HKCU; Subkey: "Software\Classes\Directory\shell\RunExt"; ValueType: string; ValueData: "Run VBScripts"; Flags: deletekey uninsdeletekey; Components: pkg_cons;
Root: HKCU; Subkey: "Software\Classes\Directory\shell\RunExt\Command"; ValueType: string; ValueData: """{app}\vbsc.exe"" -i ""%1\*.vbs"""; Components: pkg_cons;

;Add excel trusted location for templates and examples
Root: HKCU; Subkey: "Software\Microsoft\Office\{code:GetOfficeVersion|Excel}.0\Excel\Security\Trusted Locations\Selenium1"; ValueName: "Path"; ValueType: String; ValueData: "{app}\Templates"; Flags: uninsdeletekey; Check: HasExcel;
Root: HKCU; Subkey: "Software\Microsoft\Office\{code:GetOfficeVersion|Excel}.0\Excel\Security\Trusted Locations\Selenium2"; ValueName: "Path"; ValueType: String; ValueData: "{app}\Examples";  Flags: uninsdeletekey; Check: HasExcel;
Root: HKCU; Subkey: "Software\Microsoft\Office\{code:GetOfficeVersion|Word}.0\Word\Security\Trusted Locations\Selenium1";   ValueName: "Path"; ValueType: String; ValueData: "{app}\Templates"; Flags: uninsdeletekey; Check: HasWord;
Root: HKCU; Subkey: "Software\Microsoft\Office\{code:GetOfficeVersion|Word}.0\Word\Security\Trusted Locations\Selenium2";   ValueName: "Path"; ValueType: String; ValueData: "{app}\Examples";  Flags: uninsdeletekey; Check: HasWord;

;Enable WScript host in case it's been disabled
Root: HKCU; Subkey: "Software\Microsoft\Windows Script Host\Settings"; ValueName: "Enabled"; ValueType: dword; ValueData: 1;

[InstallDelete]
Type: filesandordirs; Name: "{localappdata}\Temp\Selenium"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{localappdata}\Temp\Selenium"

[Code]
var
  ALL_USERS : Boolean;
  HK : Integer;
  HK32 : Integer;

Function HasPrivileges(): Boolean;
  Begin
    Result := IsAdminLoggedOn Or IsPowerUserLoggedOn
  End;

Function GetRootDir(Param: String): String;
  Begin
    If ALL_USERS Then
      Result := ExpandConstant('{commonpf}\{#AppFolder}')
    Else
      Result := ExpandConstant('{localappdata}\{#AppFolder}');
  End;

Procedure InitRootKeys();
  Begin
    If ALL_USERS Then Begin
      HK := HKLM;
      HK32 := HKLM32;
    End Else Begin
      HK := HKCU;
      HK32 := HKCU32;
    End
  End;

Function GetOfficeVersion(app: String): String;
  Var ver: String; i: Integer;
  Begin
    If RegQueryStringValue(HKCR, app + '.Application\CurVer', '', ver) Then Begin
      For i := 1 To Length(ver) Do Begin
        If (ver[i] >= '0') And (ver[i] <= '9') Then
          Result := Result + ver[i];
      End;
    End;
  End;

Function HasExcel(): Boolean;
  Begin
    Result := RegKeyExists(HKCR, 'Excel.Application');
  End;

Function HasWord(): Boolean;
  Begin
    Result := RegKeyExists(HKCR, 'Word.Application');
  End;

Function HasNewExcel(): Boolean;
  Begin
    Result := RegKeyExists(HKCR, '.xlsm');
  End;

// .NET Framework 4.8: release 528040 or later
Function HasFramework48(): Boolean;
  Var release: Cardinal;
  Begin
    Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', release)
      And (release >= 528040);
  End;

// Uninstalls a previous installation of the same scope as this one (this
// user, or all users). One of the other scope is left alone: it needs other
// rights, and a registration for the user takes precedence over it.
Function UninstallPrevious(const appid: String): Boolean;
  Var key, name, out_cmd, exe: String; retcode, i: Integer;
  Begin
    key := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + ExpandConstant(appid) + '_is1';
    name := 'UninstallString';
    If Not RegQueryStringValue(HK, key, name, out_cmd) Then
      RegQueryStringValue(HK32, key, name, out_cmd);
    retcode := 0;
    If out_cmd <> '' Then Begin
      Log('Uninstall the previous installation: ' + out_cmd);
      Exec('>', out_cmd + ' /SILENT /NORESTART /SUPPRESSMSGBOXES', '', SW_SHOW, ewWaitUntilTerminated, retcode);
      // The uninstaller restarts itself from a temporary copy and returns at
      // once: wait until its entry and its own exe (deleted last) are gone,
      // or it would still be deleting the folder while the new files are
      // copied into it.
      exe := RemoveQuotes(out_cmd);
      For i := 1 To 240 Do Begin
        If Not RegValueExists(HK, key, name) And Not RegValueExists(HK32, key, name) And Not FileExists(exe) Then
          Break;
        Sleep(250);
      End;
      If FileExists(exe) Then
        Log('The previous uninstaller is still there after 60 s: ' + exe)
      Else
        Log('Previous installation removed');
    End;
    Result := retcode = 0;
  End;

Function BoolToStr(const value: Boolean): String;
  Begin
    If value Then Result := '1' Else Result := '0';
  End;

//---------------------------------------------------------------------------------------
// Registration
//---------------------------------------------------------------------------------------

type
  TNetLib = record
    Guid: String;
    FullName: String;
    Description: String;
    TypeVersion: String;
    Directory: String;
    PathDll: String;
    PathTlb32: String;
    PathTlb64: String;
    Runtime: String;
  end;

Procedure RegString(Const root: Integer; Const subkey, name, value: String);
  Begin
      If Not RegWriteStringValue(root, subkey, name, value) Then
         RaiseException(ExpandConstant('{cm:MsgRegistryWriteFailure}'));
  End;

// Interface registration (32/64bits Independent) :
//
// HKCU\Software\Classes\Interface\{ interface guid }
//   ""=" interface name "
//   \ProxyStubClsid32
//     ""=" interface short name "
//   \TypeLib
//     ""="{ assembly guid }"
//   \Version
//     ""=" assembly type version "
//
Procedure RegInterface_(Const lib : TNetLib; Const root: Integer; Const guid, typename, proxyStub: String);
  Var key: String;
  Begin
    key := 'Software\Classes\Interface\' + guid;
    RegDeleteKeyIncludingSubkeys(root, key);
    If Not IsUninstaller Then Begin
      RegString(root, key                        , ''         , typename         );
      RegString(root, key + '\ProxyStubClsid32'  , ''         , proxyStub        );
      RegString(root, key + '\TypeLib'           , ''         , lib.Guid         );
      RegString(root, key + '\TypeLib'           , 'Version'  , lib.TypeVersion  );
    End
  End;

Procedure RegInterface(Const lib : TNetLib; Const guid, name, proxystub: String);
  Begin
    RegInterface_(lib, HK, guid, name, proxystub);
    If IsWin64 Then
      RegInterface_(lib, HK32, guid, name, proxystub);
  End;

// Enumeration registration (32/64bits Shared) :
//
// HKCU\Software\Classes\Record\{ record guid }]
//   "Class"="Selenium.Structures.Point"
//   "Assembly"="Selenium, Version=2.0.9.0, Culture=neutral, PublicKeyToken=d499ab7f7ba4d827"
//   "RuntimeVersion"="v4.0.30319"
//   "CodeBase"="C:\...\SeleniumBasic\Selenium.dll"
//
Procedure RegRecord(Const lib : TNetLib; Const guid, typename: String);
  Var key: String;
  Begin
    key := 'Software\Classes\Record\' + guid;
    RegDeleteKeyIncludingSubkeys(HK, key);
    If Not IsUninstaller Then Begin
      RegString(HK, key, 'Class'           , typename     );
      RegString(HK, key, 'Assembly'        , lib.FullName );
      RegString(HK, key, 'RuntimeVersion'  , lib.Runtime  );
      RegString(HK, key, 'CodeBase'        , lib.PathDll  );
    End
  End;

// CLSID registration (32/64bits Independent) :
//
// Root\Software\Classes\CLSID\{ class guid }
//   ""="Selenium.WebDriver"
//   \InprocServer32
//     ""="C:\Windows\System32\mscoree.dll"
//     "Class"="Selenium.WebDriver"
//     "Assembly"="Selenium, Version=2.0.9.0, Culture=neutral, PublicKeyToken=d499ab7f7ba4d827"
//     "RuntimeVersion"="v4.0.30319"
//     "CodeBase"="C:\...\SeleniumBasic\Selenium.dll"
//     "ThreadingModel"="Both"
//   \Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}
//     ""=""
//   \ProgId
//     ""="Selenium.WebDriver"
//   \VersionIndependentProgID
//     ""="Selenium.WebDriver"
//
Procedure RegClsid(Const lib : TNetLib; Const root: Integer; Const guid, progid, typename, sysdir: String);
  Var key, skey : String;
  Begin
    key := 'Software\Classes\CLSID\' + guid;
    RegDeleteKeyIncludingSubkeys(root, key);
    If Not IsUninstaller Then Begin
      RegString(root, key, '', typename);

      skey := key + '\InprocServer32';
      RegString(root, skey, ''               , ExpandConstant(sysdir) + '\mscoree.dll' );
      RegString(root, skey, 'Class'          , typename     );
      RegString(root, skey, 'Assembly'       , lib.FullName );
      RegString(root, skey, 'RuntimeVersion' , lib.Runtime  );
      RegString(root, skey, 'CodeBase'       , lib.PathDll  );
      RegString(root, skey, 'ThreadingModel' , 'Both'       );

      skey := key + '\Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}';
      RegString(root, skey, '', '');

      skey := key + '\ProgId';
      RegString(root, skey, '', progid);

      skey := key + '\VersionIndependentProgID';
      RegString(root, skey, '', progid);
    End
  End;

// Class registration (32/64bits Shared) :
//
// HKCU\Software\Classes\[progid]
//   ""=[progid]
//   \CLSID
//     ""=[class guid]
//
Procedure RegClass(Const lib : TNetLib; Const guid, progid, typename: String);
  Var key: String;
  Begin
    key := 'Software\Classes\' + progid;
    RegDeleteKeyIncludingSubkeys(HK, key);
    If Not IsUninstaller Then Begin
      RegString(HK, key, '', progid);
      RegString(HK, key + '\CLSID', '', guid);
    End;

    RegClsid(lib, HK, guid, progid, typename, '{sys}');
    If IsWin64 Then
      RegClsid(lib, HK32, guid, progid, typename, '{syswow64}');
  End;

// TypeLib registration (32/64bits Shared) :
//
// HKCU\Software\Classes\TypeLib\[assembly guid]
//   \2.0
//     ""="App Type Library"
//     \0\win32
//       ""="C:\...\App32.tlb"
//     \0\win64
//       ""="C:\...\App64.tlb"
//     \FLAGS
//       ""="0"
//     \HELPDIR
//       ""="C:\..."
//
Procedure RegTypeLib(Const lib : TNetLib);
  Var key, skey : String;
  Begin
    key := 'Software\Classes\TypeLib\' + lib.Guid;
    RegDeleteKeyIncludingSubkeys(HK, key);
    If Not IsUninstaller Then Begin
      skey := key + '\' + lib.TypeVersion;
      RegString(HK, skey, '', lib.Description);
      RegString(HK, skey + '\FLAGS'   , ''  , '0'           );
      RegString(HK, skey + '\HELPDIR' , ''  , lib.Directory );
      RegString(HK, skey + '\0\win32' , ''  , lib.PathTlb32 );
      If IsWin64 Then
        RegString(HK, skey + '\0\win64', '' , lib.PathTlb64 );
    End
  End;

Procedure RegisterAssembly();
  Var lib : TNetLib;
  Begin
    { Includes the file generated by tools\gen-registration.ps1 }
    #include 'SeleniumBasicSetup.pas'
  End;

//---------------------------------------------------------------------------------------
// Workflow
//---------------------------------------------------------------------------------------

Function InitializeSetup() : Boolean;
  Begin
    ALL_USERS := HasPrivileges();
    InitRootKeys();
    Result := HasFramework48();
    If Not Result Then
      SuppressibleMsgBox(ExpandConstant('{cm:MsgNETFrameworkNotInstalled}'), mbCriticalError, MB_OK, IDOK);
  End;

Function InitializeUninstall() : Boolean;
  Begin
    ALL_USERS := GetPreviousData('AllUsers', '') = '1';
    InitRootKeys();
    Result := True;
  End;

Procedure RegisterPreviousData(PreviousDataKey: Integer);
  Begin
    SetPreviousData(PreviousDataKey, 'AllUsers', BoolToStr(ALL_USERS));
  End;

Procedure CurPageChanged(CurPageID: Integer);
  var lines : TStrings;
  Begin
    If CurPageID = wpReady Then Begin
      lines := Wizardform.ReadyMemo.Lines;
      If ALL_USERS Then
        lines.Insert(0, 'Install folder / All Users :')
      Else
        lines.Insert(0, 'Install folder / Current User :');

     lines.Insert(1, ExpandConstant('{app}'));
     lines.Insert(2, '');
    End;
  End;

// Before anything is copied, so that the folder is empty again.
Function PrepareToInstall(var NeedsRestart: Boolean): String;
  Begin
    UninstallPrevious('SeleniumWrapper');
    UninstallPrevious('{#OriginalAppID}');
    Result := '';
  End;

Procedure CurStepChanged(CurStep: TSetupStep);
  Begin
    If CurStep = ssPostInstall Then
      RegisterAssembly();
  End;

Procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
  Begin
    If CurUninstallStep = usUninstall Then Begin
      RegisterAssembly(); //Only deletes the main keys
    End;
  End;
