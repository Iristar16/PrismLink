[Setup]
AppId=PrismLink.Desktop
AppName=PrismLink
AppVersion=1.2.3
VersionInfoVersion=1.2.3.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\PrismLink
DisableDirPage=yes
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\PrismLink.exe
SetupIconFile=..\src\Assets\PrismLink.ico
WizardStyle=modern dynamic
OutputDir=..\dist\1.2.3
OutputBaseFilename=PrismLink-Setup-x64
Compression=lzma2/fast
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Default.isl"

[LangOptions]
zh.LanguageName=简体中文
zh.LanguageID=$0804
zh.DialogFontName=Microsoft YaHei UI

[CustomMessages]
zh.OpenApp=打开 PrismLink
en.OpenApp=Open PrismLink

[Files]
Source: "..\Quickstart.md"; DestDir: "{app}"
Source: "..\dist\1.2.3\PrismLink.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\使用说明.md"; DestDir: "{app}"
Source: "..\第三方组件.md"; DestDir: "{app}"
Source: "..\licenses\*.txt"; DestDir: "{app}\licenses"

[Icons]
Name: "{userprograms}\PrismLink"; Filename: "{app}\PrismLink.exe"

[Run]
Filename: "{app}\PrismLink.exe"; Description: "{cm:OpenApp}"; Flags: postinstall nowait skipifsilent

[Messages]
en.ReadyLabel2b=Click Install to continue. Anyone with your sharing password can control this computer while sharing is on. Stop sharing to revoke access.
zh.SetupAppTitle=安装
zh.SetupWindowTitle=安装 %1
zh.WizardReady=准备安装
zh.ReadyLabel1=将在当前 Windows 账户下安装 [name] 并添加开始菜单快捷方式。
zh.ReadyLabel2b=点击“安装”继续。开启共享后，默认使用验证码确认配对。若你设置了共享密码，知道密码的人可直接控制本机。停止共享后密码失效。
zh.ReadyMemoDir=安装位置
zh.WizardPreparing=正在准备安装
zh.WizardInstalling=正在安装
zh.InstallingLabel=正在安装 [name]，请稍候。
zh.StatusCreateDirs=正在创建文件夹…
zh.StatusExtractFiles=正在解压文件…
zh.StatusCreateIcons=正在创建快捷方式…
zh.StatusCreateRegistryEntries=正在写入注册信息…
zh.StatusSavingUninstall=正在保存卸载信息…
zh.StatusRunProgram=即将完成安装…
zh.StatusRollback=正在撤销更改…
zh.FinishedHeadingLabel=[name] 安装完成
zh.FinishedLabel=可在开始菜单中打开 [name]。
zh.ClickFinish=点击“完成”退出安装程序。
zh.ButtonInstall=安装(&I)
zh.ButtonCancel=取消
zh.ButtonFinish=完成(&F)
zh.ButtonYes=是(&Y)
zh.ButtonNo=否(&N)
zh.ExitSetupTitle=退出安装
zh.ExitSetupMessage=安装尚未完成，确定要退出吗？
zh.UninstallAppTitle=卸载
zh.UninstallAppFullTitle=卸载 %1
zh.ConfirmUninstall=确定要卸载 %1 吗？本机的偏好设置和已释放的串流组件将保留。
zh.WizardUninstalling=正在卸载
zh.UninstallStatusLabel=正在卸载 %1，请稍候。
zh.StatusUninstalling=正在卸载 %1…
zh.UninstalledAll=已卸载 %1。
