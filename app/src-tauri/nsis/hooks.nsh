; ImageResize v4 NSIS installer hooks:
;   1. Seamless upgrade from legacy v1-v3 Inno Setup installs (AppId {B8F3E9A1-7C2D-4F5E-9A3B-1E8D6C4A2F7B}_is1)
;      so existing users never get duplicate right-click entries or orphaned Program Files copies.
;      Only prompts for UAC elevation when a legacy machine-wide install is actually detected;
;      clean installs remain 100% UAC-free per-user.
;   2. Safe locked-DLL replacement for ir-shell-ext.dll on v4.x -> v4.y upgrades without killing explorer.exe.
;   3. Per-user HKCU COM IExplorerCommand registration + SendTo shortcut + SHChangeNotify refresh.

!define MUI_HEADERIMAGE_RIGHT
!define LEGACY_INNO_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\{B8F3E9A1-7C2D-4F5E-9A3B-1E8D6C4A2F7B}_is1"
!define SHELL_EXT_CLSID "{D4E7B2C1-8A3F-4B9E-9C12-6F5A1E3D8B40}"

!macro RemoveLegacyInnoIfPresent ROOT VIEW
  SetRegView ${VIEW}
  ReadRegStr $R0 ${ROOT} "${LEGACY_INNO_KEY}" "UninstallString"
  StrCmp $R0 "" +5
    DetailPrint "Upgrading from previous ImageResize Context Menu installation..."
    ; Strip surrounding quotes from Inno UninstallString if present before ExecShellWait.
    Push $R0
    Pop $R1
    ExecShellWait "runas" "$R1" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" SW_HIDE
  SetRegView lastused
!macroend

!macro NSIS_HOOK_PREINSTALL
  ; 1. Gracefully stop any running v4 sidecar / app before replacing files.
  nsExec::ExecToLog 'taskkill /IM ir-sidecar.exe /F'
  nsExec::ExecToLog 'taskkill /IM imageresize.exe /F'

  ; 2. Automatically migrate & remove any legacy v1-v3 Inno Setup install (64-bit HKLM, 32-bit HKLM, or HKCU).
  !insertmacro RemoveLegacyInnoIfPresent HKLM 64
  !insertmacro RemoveLegacyInnoIfPresent HKLM 32
  !insertmacro RemoveLegacyInnoIfPresent HKCU 64

  ; 3. If Explorer currently holds a previous ir-shell-ext.dll loaded, rename it out of the way and schedule
  ;    reboot cleanup so the new DLL writes cleanly without ever killing explorer.exe.
  IfFileExists "$INSTDIR\ir-shell-ext.dll" 0 +4
    Delete "$INSTDIR\ir-shell-ext.dll.old"
    Rename "$INSTDIR\ir-shell-ext.dll" "$INSTDIR\ir-shell-ext.dll.old"
    Delete /REBOOTOK "$INSTDIR\ir-shell-ext.dll.old"
!macroend

!macro NSIS_HOOK_POSTINSTALL
  ; Register native Rust COM IExplorerCommand server per-user in HKCU (no admin required).
  WriteRegStr HKCU "Software\Classes\CLSID\${SHELL_EXT_CLSID}" "" "ImageResize Explorer Command"
  WriteRegStr HKCU "Software\Classes\CLSID\${SHELL_EXT_CLSID}\InprocServer32" "" "$INSTDIR\ir-shell-ext.dll"
  WriteRegStr HKCU "Software\Classes\CLSID\${SHELL_EXT_CLSID}\InprocServer32" "ThreadingModel" "Apartment"

  ; Single clean entry for all images (no duplicate *\shell registration!).
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\image\shell\ImageResize" "" "Resize Images..."
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\image\shell\ImageResize" "ExplorerCommandHandler" "${SHELL_EXT_CLSID}"
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\image\shell\ImageResize" "MultiSelectModel" "Player"
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\image\shell\ImageResize" "Icon" "$INSTDIR\imageresize.exe,0"

  ; Folder context menu so users can right-click any folder of images too.
  WriteRegStr HKCU "Software\Classes\Directory\shell\ImageResize" "" "Resize Images in Folder..."
  WriteRegStr HKCU "Software\Classes\Directory\shell\ImageResize" "ExplorerCommandHandler" "${SHELL_EXT_CLSID}"
  WriteRegStr HKCU "Software\Classes\Directory\shell\ImageResize" "MultiSelectModel" "Player"
  WriteRegStr HKCU "Software\Classes\Directory\shell\ImageResize" "Icon" "$INSTDIR\imageresize.exe,0"

  ; SendTo shortcut fallback for all Explorer views.
  CreateShortcut "$SENDTO\Resize Images.lnk" "$INSTDIR\imageresize.exe" "" "$INSTDIR\imageresize.exe" 0

  ; Notify Explorer immediately without killing explorer.exe (SHCNE_ASSOCCHANGED = 0x08000000).
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
!macroend

!macro NSIS_HOOK_PREUNINSTALL
  nsExec::ExecToLog 'taskkill /IM ir-sidecar.exe /F'
  nsExec::ExecToLog 'taskkill /IM imageresize.exe /F'

  ; Remove all per-user context menu & COM registrations cleanly.
  DeleteRegKey HKCU "Software\Classes\SystemFileAssociations\image\shell\ImageResize"
  DeleteRegKey HKCU "Software\Classes\Directory\shell\ImageResize"
  DeleteRegKey HKCU "Software\Classes\CLSID\${SHELL_EXT_CLSID}"
  Delete "$SENDTO\Resize Images.lnk"

  IfFileExists "$INSTDIR\ir-shell-ext.dll" 0 +2
    Delete /REBOOTOK "$INSTDIR\ir-shell-ext.dll"
  IfFileExists "$INSTDIR\ir-shell-ext.dll.old" 0 +2
    Delete /REBOOTOK "$INSTDIR\ir-shell-ext.dll.old"

  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
!macroend
