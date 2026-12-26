; Inno Setup script for PMshield (Windows x64).
; Built by the release workflow after publishing and obfuscating:
;   ISCC.exe /DAppVersion=<version> installer\PMshield.iss
; Expected source directory: publish\PMshield-win-x64 (created by the pipeline).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

#define AppName "PMshield"
#define AppExeName "PMshield.exe"
#define AppPublisher "PMshield"
#define AppURL "https://github.com/phongnv150696/PMshield"

[Setup]
AppId={{8D4B7F2A-3C64-4E1D-9A3F-5B0C1E2D7A61}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
VersionInfoCompany={#AppPublisher}
DefaultDirName={autopf}\PMshield
DefaultGroupName={#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=PMshield-Setup-{#AppVersion}
SetupIconFile=..\src\PMshield.App\Assets\pmshield.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
MinVersion=10.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupAppTitle=Thiết lập PMshield
SetupWindowTitle=Thiết lập %1
UninstallAppTitle=Gỡ cài đặt
UninstallAppFullTitle=Gỡ cài đặt %1
InformationTitle=Thông báo
ConfirmTitle=Xác nhận
ErrorTitle=Lỗi
ExitSetupTitle=Thoát trình cài đặt
ExitSetupMessage=Trình cài đặt chưa hoàn tất. Nếu thoát bây giờ, PMshield sẽ chưa được cài.%n%nBạn vẫn muốn thoát?
AdminPrivilegesRequired=Bạn cần đăng nhập bằng tài khoản quản trị để cài đặt chương trình này.
ButtonBack=< &Quay lại
ButtonNext=&Tiếp tục >
ButtonInstall=&Cài đặt
ButtonOK=OK
ButtonCancel=Hủy
ButtonYes=&Có
ButtonNo=&Không
ButtonFinish=&Hoàn tất
ClickNext=Bấm Tiếp tục để tiếp tục hoặc Hủy để thoát.
WelcomeLabel1=Chào mừng bạn đến với trình cài đặt [name]
WelcomeLabel2=Trình cài đặt sẽ cài [name/ver] vào máy tính.%n%nNên đóng PMshield trước khi tiếp tục.
WizardReady=Sẵn sàng cài đặt
ReadyLabel1=Trình cài đặt đã sẵn sàng để cài [name] vào máy tính của bạn.
ReadyLabel2a=Bấm Cài đặt để bắt đầu, hoặc Quay lại để xem lại thiết lập.
ReadyLabel2b=Bấm Cài đặt để bắt đầu.
ReadyMemoDir=Thư mục cài đặt:
ReadyMemoGroup=Thư mục Start Menu:
WizardPreparing=Chuẩn bị cài đặt
PreparingDesc=Đang chuẩn bị cài [name] vào máy tính của bạn.
WizardInstalling=Đang cài đặt
InstallingLabel=Vui lòng chờ trong khi trình cài đặt cài [name] vào máy tính.
StatusExtractFiles=Đang giải nén tệp...
StatusCreateIcons=Đang tạo lối tắt...
StatusRunProgram=Đang hoàn tất cài đặt...
FinishedHeadingLabel=Đã cài đặt xong [name]
FinishedLabelNoIcons=Trình cài đặt đã cài [name] xong.
FinishedLabel=Trình cài đặt đã cài [name] xong. Bạn có thể mở lại bằng lối tắt ngoài màn hình hoặc trong Start Menu.
ClickFinish=Bấm Hoàn tất để đóng trình cài đặt.
ConfirmUninstall=Bạn có chắc muốn gỡ cài đặt %1 và toàn bộ thành phần của nó?
UninstallStatusLabel=Vui lòng chờ trong khi gỡ %1 khỏi máy tính.
UninstalledAll=Đã gỡ cài đặt %1 thành công.
UninstalledMost=Đã gỡ cài đặt %1.%n%nMột số thành phần không thể xóa tự động.

[Files]
Source: "..\publish\PMshield-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "PMshield - Bảo vệ dữ liệu và khôi phục tệp"
Name: "{autoprograms}\Gỡ cài đặt {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "PMshield - Bảo vệ dữ liệu và khôi phục tệp"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Mở PMshield ngay"; Flags: postinstall nowait skipifsilent runascurrentuser

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-ScheduledTask | Where-Object {{ $_.TaskName -like 'PMshield-history-*' }} | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue"""; Flags: runhidden; RunOnceId: "RemoveHistoryLogonTasks"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\AdminSchedules"
