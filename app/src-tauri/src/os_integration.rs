//! Cross-platform OS file-manager integration status, one-click install/repair/uninstall,
//! and legacy v1-v3 migration detection (Windows HKCU COM IExplorerCommand, macOS Finder Quick Action,
//! Linux Dolphin KIO / Nautilus scripts / Nemo actions).

use serde::Serialize;

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct IntegrationItem {
    pub id: String,
    pub label: String,
    pub installed: bool,
    pub detail: String,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OsIntegrationStatus {
    pub platform: String,
    pub items: Vec<IntegrationItem>,
    pub legacy_detected: bool,
    pub legacy_detail: Option<String>,
}

#[cfg(windows)]
mod platform {
    use super::*;
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;
    use std::path::PathBuf;
    use windows_sys::Win32::System::Registry::{
        RegCloseKey, RegCreateKeyExW, RegDeleteTreeW, RegOpenKeyExW, RegSetValueExW, HKEY,
        HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, KEY_READ, KEY_WRITE, REG_SZ,
    };
    use windows_sys::Win32::UI::Shell::{SHChangeNotify, SHCNE_ASSOCCHANGED, SHCNF_IDLIST};

    const CLSID: &str = "{D4E7B2C1-8A3F-4B9E-9C12-6F5A1E3D8B40}";
    const LEGACY_INNO_KEY: &str =
        r"Software\Microsoft\Windows\CurrentVersion\Uninstall\{B8F3E9A1-7C2D-4F5E-9A3B-1E8D6C4A2F7B}_is1";
    const LEGACY_VERB_KEY: &str = r"Software\Classes\SystemFileAssociations\.jpg\shell\ResizeImage";

    fn wide(s: &str) -> Vec<u16> {
        OsStr::new(s).encode_wide().chain(Some(0)).collect()
    }

    fn key_exists(root: HKEY, subkey: &str) -> bool {
        let mut hkey: HKEY = std::ptr::null_mut();
        let rc = unsafe { RegOpenKeyExW(root, wide(subkey).as_ptr(), 0, KEY_READ, &mut hkey) };
        if rc == 0 {
            unsafe { RegCloseKey(hkey) };
            true
        } else {
            false
        }
    }

    fn set_reg_sz(root: HKEY, subkey: &str, name: &str, value: &str) -> Result<(), String> {
        let mut hkey: HKEY = std::ptr::null_mut();
        let rc = unsafe {
            RegCreateKeyExW(
                root,
                wide(subkey).as_ptr(),
                0,
                std::ptr::null_mut(),
                0,
                KEY_WRITE,
                std::ptr::null(),
                &mut hkey,
                std::ptr::null_mut(),
            )
        };
        if rc != 0 {
            return Err(format!("Could not open registry key '{subkey}' (code {rc})."));
        }
        let val_w = wide(value);
        let name_w = wide(name);
        let name_ptr = if name.is_empty() {
            std::ptr::null()
        } else {
            name_w.as_ptr()
        };
        let set_rc = unsafe {
            RegSetValueExW(
                hkey,
                name_ptr,
                0,
                REG_SZ,
                val_w.as_ptr().cast(),
                (val_w.len() * 2) as u32,
            )
        };
        unsafe { RegCloseKey(hkey) };
        if set_rc != 0 {
            return Err(format!("Could not write registry value '{name}' (code {set_rc})."));
        }
        Ok(())
    }

    fn delete_tree(root: HKEY, subkey: &str) {
        unsafe {
            let _ = RegDeleteTreeW(root, wide(subkey).as_ptr());
        }
    }

    fn notify_explorer() {
        unsafe {
            SHChangeNotify(SHCNE_ASSOCCHANGED as i32, SHCNF_IDLIST, std::ptr::null(), std::ptr::null());
        }
    }

    fn dll_path() -> Option<PathBuf> {
        let exe = std::env::current_exe().ok()?;
        let direct = exe.parent()?.join("ir-shell-ext.dll");
        if direct.is_file() {
            return Some(direct);
        }
        let dev = exe.parent()?.join("binaries").join("ir-shell-ext.dll");
        dev.is_file().then_some(dev)
    }

    pub fn status() -> OsIntegrationStatus {
        let com_ok = key_exists(HKEY_CURRENT_USER, &format!(r"Software\Classes\CLSID\{CLSID}\InprocServer32"));
        let img_ok = key_exists(HKEY_CURRENT_USER, r"Software\Classes\SystemFileAssociations\image\shell\ImageResize");
        let dir_ok = key_exists(HKEY_CURRENT_USER, r"Software\Classes\Directory\shell\ImageResize");
        let legacy = key_exists(HKEY_LOCAL_MACHINE, LEGACY_INNO_KEY)
            || key_exists(HKEY_CURRENT_USER, LEGACY_INNO_KEY)
            || key_exists(HKEY_LOCAL_MACHINE, LEGACY_VERB_KEY);

        OsIntegrationStatus {
            platform: "windows".into(),
            items: vec![
                IntegrationItem {
                    id: "explorer-images".into(),
                    label: "Explorer right-click on images (COM IExplorerCommand)".into(),
                    installed: com_ok && img_ok,
                    detail: "Per-user HKCU registration supporting 1 to 10,000+ Desktop, OneDrive, and Explorer files.".into(),
                },
                IntegrationItem {
                    id: "explorer-folders".into(),
                    label: "Explorer right-click on folders".into(),
                    installed: com_ok && dir_ok,
                    detail: "Right-click any folder to batch-resize images inside it.".into(),
                },
            ],
            legacy_detected: legacy,
            legacy_detail: legacy.then(|| {
                "An older v1-v3 ImageResize Context Menu installation was detected. Click Clean Up Legacy to remove duplicate right-click entries.".into()
            }),
        }
    }

    pub fn install() -> Result<OsIntegrationStatus, String> {
        let exe = std::env::current_exe().map_err(|e| e.to_string())?;
        let dll = dll_path().ok_or("ir-shell-ext.dll was not found beside the application.")?;

        let clsid_key = format!(r"Software\Classes\CLSID\{CLSID}");
        let inproc_key = format!(r"{clsid_key}\InprocServer32");
        set_reg_sz(HKEY_CURRENT_USER, &clsid_key, "", "ImageResize Explorer Command")?;
        set_reg_sz(HKEY_CURRENT_USER, &inproc_key, "", &dll.to_string_lossy())?;
        set_reg_sz(HKEY_CURRENT_USER, &inproc_key, "ThreadingModel", "Apartment")?;

        let icon = format!("{},0", exe.to_string_lossy());
        for (verb_key, title) in [
            (r"Software\Classes\SystemFileAssociations\image\shell\ImageResize", "Resize Images..."),
            (r"Software\Classes\Directory\shell\ImageResize", "Resize Images in Folder..."),
        ] {
            set_reg_sz(HKEY_CURRENT_USER, verb_key, "", title)?;
            set_reg_sz(HKEY_CURRENT_USER, verb_key, "ExplorerCommandHandler", CLSID)?;
            set_reg_sz(HKEY_CURRENT_USER, verb_key, "MultiSelectModel", "Player")?;
            set_reg_sz(HKEY_CURRENT_USER, verb_key, "Icon", &icon)?;
        }

        notify_explorer();
        Ok(status())
    }

    pub fn uninstall() -> Result<OsIntegrationStatus, String> {
        delete_tree(HKEY_CURRENT_USER, r"Software\Classes\SystemFileAssociations\image\shell\ImageResize");
        delete_tree(HKEY_CURRENT_USER, r"Software\Classes\Directory\shell\ImageResize");
        delete_tree(HKEY_CURRENT_USER, &format!(r"Software\Classes\CLSID\{CLSID}"));
        notify_explorer();
        Ok(status())
    }

    pub fn cleanup_legacy() -> Result<OsIntegrationStatus, String> {
        // Trigger elevated legacy Inno uninstaller if present in HKLM.
        let ps = format!(
            "$k = Get-ItemProperty 'HKLM:\\{LEGACY_INNO_KEY}','HKLM:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{{B8F3E9A1-7C2D-4F5E-9A3B-1E8D6C4A2F7B}}_is1' -ErrorAction SilentlyContinue | Select-Object -First 1; if ($k -and $k.UninstallString) {{ Start-Process -FilePath ($k.UninstallString.Trim('\"')) -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Verb RunAs -Wait }}"
        );
        let _ = std::process::Command::new("powershell")
            .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", &ps])
            .status();
        notify_explorer();
        Ok(status())
    }
}

#[cfg(target_os = "macos")]
mod platform {
    use super::*;
    use std::path::PathBuf;

    const WORKFLOW_XML: &str = r#"<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>AMApplicationBuild</key><string>523</string>
  <key>AMApplicationVersion</key><string>2.10</string>
  <key>AMDocumentVersion</key><string>2</string>
  <key>actions</key><array><dict><key>action</key><dict>
    <key>AMAccepts</key><dict><key>Container</key><string>List</string><key>Optional</key><true/><key>Types</key><array><string>com.apple.cocoa.path</string></array></dict>
    <key>AMActionVersion</key><string>2.0.3</string>
    <key>ActionBundlePath</key><string>/System/Library/Automator/Run Shell Script.action</string>
    <key>ActionName</key><string>Run Shell Script</string>
    <key>ActionParameters</key><dict>
      <key>COMMAND_STRING</key><string>open -b uk.co.aptitude.imageresize --args "$@"</string>
      <key>CheckedForUserDefaultShell</key><true/>
      <key>inputMethod</key><integer>1</integer>
      <key>shell</key><string>/bin/zsh</string>
      <key>source</key><string></string>
    </dict>
    <key>BundleIdentifier</key><string>com.apple.RunShellScript</string>
    <key>Class Name</key><string>RunShellScriptAction</string>
  </dict></dict></array>
  <key>workflowMetaData</key><dict>
    <key>serviceApplicationBundleID</key><string>com.apple.finder</string>
    <key>serviceInputTypeIdentifier</key><string>com.apple.Automator.fileSystemObject.image</string>
    <key>serviceOutputTypeIdentifier</key><string>com.apple.Automator.nothing</string>
    <key>workflowTypeIdentifier</key><string>com.apple.Automator.servicesMenu</string>
  </dict>
</dict></plist>"#;

    fn workflow_dir() -> Option<PathBuf> {
        let home = std::env::var_os("HOME").map(PathBuf::from)?;
        Some(home.join("Library").join("Services").join("Resize Images.workflow"))
    }

    pub fn auto_migrate_macos_workflow() {
        if let Some(dir) = workflow_dir() {
            let doc = dir.join("Contents").join("document.wflow");
            if let Ok(content) = std::fs::read_to_string(&doc) {
                if content.contains("open -n -a") {
                    let _ = std::fs::write(&doc, WORKFLOW_XML);
                    log::info!("Upgraded legacy macOS Finder Quick Action to bundle-ID launcher.");
                }
            }
        }
    }

    pub fn status() -> OsIntegrationStatus {
        let installed = workflow_dir().is_some_and(|d| d.join("Contents").join("document.wflow").is_file());
        OsIntegrationStatus {
            platform: "macos".into(),
            items: vec![IntegrationItem {
                id: "finder-quick-action".into(),
                label: "Finder Quick Action (Services -> Resize Images)".into(),
                installed,
                detail: "Installs ~/Library/Services/Resize Images.workflow using bundle-ID launch (no hardcoded /Applications path).".into(),
            }],
            legacy_detected: false,
            legacy_detail: None,
        }
    }

    pub fn install() -> Result<OsIntegrationStatus, String> {
        let dir = workflow_dir().ok_or("Could not resolve $HOME.")?;
        let contents = dir.join("Contents");
        std::fs::create_dir_all(&contents).map_err(|e| e.to_string())?;
        std::fs::write(contents.join("document.wflow"), WORKFLOW_XML).map_err(|e| e.to_string())?;
        Ok(status())
    }

    pub fn uninstall() -> Result<OsIntegrationStatus, String> {
        if let Some(dir) = workflow_dir() {
            let _ = std::fs::remove_dir_all(dir);
        }
        Ok(status())
    }

    pub fn cleanup_legacy() -> Result<OsIntegrationStatus, String> {
        auto_migrate_macos_workflow();
        Ok(status())
    }
}

#[cfg(all(unix, not(target_os = "macos")))]
mod platform {
    use super::*;
    use std::os::unix::fs::PermissionsExt;
    use std::path::PathBuf;

    fn home() -> Option<PathBuf> {
        std::env::var_os("HOME").map(PathBuf::from)
    }

    fn exec_cmd() -> String {
        std::env::var("APPIMAGE")
            .ok()
            .filter(|v| !v.is_empty())
            .or_else(|| std::env::current_exe().ok().map(|p| p.to_string_lossy().into_owned()))
            .unwrap_or_else(|| "imageresize".into())
    }

    pub fn status() -> OsIntegrationStatus {
        let h = home().unwrap_or_default();
        let dolphin = h.join(".local/share/kio/servicemenus/imageresize.desktop").is_file();
        let nautilus = h.join(".local/share/nautilus/scripts/Resize Images").is_file();
        let nemo = h.join(".local/share/nemo/actions/imageresize.nemo_action").is_file();
        OsIntegrationStatus {
            platform: "linux".into(),
            items: vec![
                IntegrationItem {
                    id: "dolphin".into(),
                    label: "KDE Dolphin ServiceMenu".into(),
                    installed: dolphin,
                    detail: "~/.local/share/kio/servicemenus/imageresize.desktop".into(),
                },
                IntegrationItem {
                    id: "nautilus".into(),
                    label: "GNOME Files (Nautilus) Script".into(),
                    installed: nautilus,
                    detail: "~/.local/share/nautilus/scripts/Resize Images".into(),
                },
                IntegrationItem {
                    id: "nemo".into(),
                    label: "Cinnamon Nemo Action".into(),
                    installed: nemo,
                    detail: "~/.local/share/nemo/actions/imageresize.nemo_action".into(),
                },
            ],
            legacy_detected: false,
            legacy_detail: None,
        }
    }

    pub fn install() -> Result<OsIntegrationStatus, String> {
        let h = home().ok_or("Could not resolve $HOME.")?;
        let exe = exec_cmd();

        // KDE Dolphin ServiceMenu
        let dolphin_path = h.join(".local/share/kio/servicemenus/imageresize.desktop");
        if let Some(p) = dolphin_path.parent() {
            let _ = std::fs::create_dir_all(p);
        }
        let dolphin_content = format!(
            "[Desktop Entry]\nType=Service\nMimeType=image/*;inode/directory;\nActions=resizeImages\n\n[Desktop Action resizeImages]\nName=Resize Images...\nIcon=imageresize\nExec=\"{exe}\" %F\n"
        );
        std::fs::write(&dolphin_path, dolphin_content).map_err(|e| e.to_string())?;
        let _ = std::fs::set_permissions(&dolphin_path, std::fs::Permissions::from_mode(0o755));

        // GNOME Nautilus Script
        let nautilus_path = h.join(".local/share/nautilus/scripts/Resize Images");
        if let Some(p) = nautilus_path.parent() {
            let _ = std::fs::create_dir_all(p);
        }
        let nautilus_content = format!(
            "#!/usr/bin/env bash\nset -euo pipefail\nmapfile -t files <<< \"${{NAUTILUS_SCRIPT_SELECTED_FILE_PATHS:-}}\"\nexec \"{exe}\" \"${{files[@]}}\"\n"
        );
        std::fs::write(&nautilus_path, nautilus_content).map_err(|e| e.to_string())?;
        let _ = std::fs::set_permissions(&nautilus_path, std::fs::Permissions::from_mode(0o755));

        // Cinnamon Nemo Action
        let nemo_path = h.join(".local/share/nemo/actions/imageresize.nemo_action");
        if let Some(p) = nemo_path.parent() {
            let _ = std::fs::create_dir_all(p);
        }
        let nemo_content = format!(
            "[Nemo Action]\nName=Resize Images...\nComment=Batch resize selected images\nExec=\"{exe}\" %F\nSelection=any\nExtensions=jpg;jpeg;png;webp;avif;heic;heif;gif;bmp;tif;tiff;dir;\n"
        );
        std::fs::write(&nemo_path, nemo_content).map_err(|e| e.to_string())?;

        Ok(status())
    }

    pub fn uninstall() -> Result<OsIntegrationStatus, String> {
        if let Some(h) = home() {
            let _ = std::fs::remove_file(h.join(".local/share/kio/servicemenus/imageresize.desktop"));
            let _ = std::fs::remove_file(h.join(".local/share/nautilus/scripts/Resize Images"));
            let _ = std::fs::remove_file(h.join(".local/share/nemo/actions/imageresize.nemo_action"));
        }
        Ok(status())
    }

    pub fn cleanup_legacy() -> Result<OsIntegrationStatus, String> {
        Ok(status())
    }
}

pub fn status() -> OsIntegrationStatus {
    platform::status()
}

pub fn install() -> Result<OsIntegrationStatus, String> {
    platform::install()
}

pub fn uninstall() -> Result<OsIntegrationStatus, String> {
    platform::uninstall()
}

pub fn cleanup_legacy() -> Result<OsIntegrationStatus, String> {
    platform::cleanup_legacy()
}

#[cfg(target_os = "macos")]
pub fn auto_migrate_macos_workflow() {
    platform::auto_migrate_macos_workflow();
}
