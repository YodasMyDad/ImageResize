//! Native Windows Explorer COM `IExplorerCommand` shell extension for ImageResize.
//!
//! Registered per-user under `HKCU\Software\Classes\CLSID\{D4E7B2C1-8A3F-4B9E-9C12-6F5A1E3D8B40}`
//! and bound via `ExplorerCommandHandler` + `MultiSelectModel = Player`. Receives 1 to 10,000+
//! selected items (Desktop, File Explorer, OneDrive, Search, folders) in a single atomic COM call,
//! writes UTF-8 paths to a handoff response file (`--files-list`), and launches `imageresize.exe`.
//! Zero `explorer.exe` memory injection, zero process storms, zero 32 KB CLI length truncation.

#![cfg(windows)]
#![allow(non_snake_case)]

use std::ffi::{c_void, OsString};
use std::fs::{self, File};
use std::io::Write;
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::time::{SystemTime, UNIX_EPOCH};

use windows::Win32::Foundation::{
    CLASS_E_CLASSNOTAVAILABLE, CLASS_E_NOAGGREGATION, E_INVALIDARG, E_NOTIMPL, E_POINTER, HMODULE,
    MAX_PATH, S_FALSE, S_OK,
};
use windows::Win32::System::Com::{CoTaskMemAlloc, IBindCtx, IClassFactory, IClassFactory_Impl};
use windows::Win32::System::LibraryLoader::GetModuleFileNameW;
use windows::Win32::System::Threading::{
    CreateProcessW, CREATE_NO_WINDOW, PROCESS_INFORMATION, STARTUPINFOW,
};
use windows::Win32::UI::Shell::{
    IEnumExplorerCommand, IExplorerCommand, IExplorerCommand_Impl, IShellItemArray, ECF_DEFAULT,
    ECS_ENABLED, SIGDN_FILESYSPATH,
};
use windows_core::{implement, IUnknown, Interface, Ref, GUID, HRESULT, PWSTR};

/// Fixed CLSID for ImageResize's Explorer Command Handler.
/// Must match `hooks.nsh`, `os_integration.rs`, and `AppxManifest.xml`.
const CLSID_IMAGERESIZE_COMMAND: GUID = GUID::from_u128(0xD4E7B2C1_8A3F_4B9E_9C12_6F5A1E3D8B40);

static DLL_HMODULE: AtomicUsize = AtomicUsize::new(0);
static ACTIVE_OBJECTS: AtomicUsize = AtomicUsize::new(0);
static SERVER_LOCKS: AtomicUsize = AtomicUsize::new(0);

#[no_mangle]
pub extern "system" fn DllMain(
    hinst_dll: HMODULE,
    fdw_reason: u32,
    _lpv_reserved: *mut c_void,
) -> i32 {
    const DLL_PROCESS_ATTACH: u32 = 1;
    if fdw_reason == DLL_PROCESS_ATTACH {
        DLL_HMODULE.store(hinst_dll.0 as usize, Ordering::Relaxed);
    }
    1
}

#[no_mangle]
pub extern "system" fn DllCanUnloadNow() -> HRESULT {
    if ACTIVE_OBJECTS.load(Ordering::Acquire) == 0 && SERVER_LOCKS.load(Ordering::Acquire) == 0 {
        S_OK
    } else {
        S_FALSE
    }
}

/// Standard COM class factory entry point exported by the shell extension DLL.
///
/// # Safety
/// `rclsid`, `riid`, and `ppv` must either be null (handled safely) or valid pointers matching
/// the Win32 COM `DllGetClassObject` ABI contract.
#[no_mangle]
pub unsafe extern "system" fn DllGetClassObject(
    rclsid: *const GUID,
    riid: *const GUID,
    ppv: *mut *mut c_void,
) -> HRESULT {
    if ppv.is_null() {
        return E_POINTER;
    }
    *ppv = std::ptr::null_mut();
    if rclsid.is_null() || riid.is_null() {
        return E_INVALIDARG;
    }
    if *rclsid != CLSID_IMAGERESIZE_COMMAND {
        return CLASS_E_CLASSNOTAVAILABLE;
    }

    let factory: IClassFactory = ImageResizeClassFactory.into();
    factory.query(riid, ppv)
}

#[implement(IClassFactory)]
struct ImageResizeClassFactory;

impl IClassFactory_Impl for ImageResizeClassFactory_Impl {
    fn CreateInstance(
        &self,
        punkouter: Ref<'_, IUnknown>,
        riid: *const GUID,
        ppvobject: *mut *mut c_void,
    ) -> windows_core::Result<()> {
        if ppvobject.is_null() {
            return Err(E_POINTER.into());
        }
        unsafe { *ppvobject = std::ptr::null_mut() };

        if !punkouter.is_null() {
            return Err(CLASS_E_NOAGGREGATION.into());
        }
        if riid.is_null() {
            return Err(E_INVALIDARG.into());
        }

        let cmd: IExplorerCommand = ImageResizeCommand::new().into();
        let hr = unsafe { cmd.query(riid, ppvobject) };
        if hr.is_ok() {
            Ok(())
        } else {
            Err(hr.into())
        }
    }

    fn LockServer(&self, flock: windows_core::BOOL) -> windows_core::Result<()> {
        if flock.as_bool() {
            SERVER_LOCKS.fetch_add(1, Ordering::AcqRel);
        } else {
            SERVER_LOCKS.fetch_sub(1, Ordering::AcqRel);
        }
        Ok(())
    }
}

#[implement(IExplorerCommand)]
struct ImageResizeCommand;

impl ImageResizeCommand {
    fn new() -> Self {
        ACTIVE_OBJECTS.fetch_add(1, Ordering::AcqRel);
        Self
    }
}

impl Drop for ImageResizeCommand {
    fn drop(&mut self) {
        ACTIVE_OBJECTS.fetch_sub(1, Ordering::AcqRel);
    }
}

impl IExplorerCommand_Impl for ImageResizeCommand_Impl {
    fn GetTitle(&self, _psiitemarray: Ref<'_, IShellItemArray>) -> windows_core::Result<PWSTR> {
        alloc_co_task_str("Resize Images...")
    }

    fn GetIcon(&self, _psiitemarray: Ref<'_, IShellItemArray>) -> windows_core::Result<PWSTR> {
        let icon_spec = resolve_app_exe()
            .map(|exe| format!("{},0", exe.display()))
            .unwrap_or_default();
        alloc_co_task_str(&icon_spec)
    }

    fn GetToolTip(&self, _psiitemarray: Ref<'_, IShellItemArray>) -> windows_core::Result<PWSTR> {
        alloc_co_task_str("Resize or convert selected images with ImageResize")
    }

    fn GetCanonicalName(&self) -> windows_core::Result<GUID> {
        Ok(CLSID_IMAGERESIZE_COMMAND)
    }

    fn GetState(
        &self,
        _psiitemarray: Ref<'_, IShellItemArray>,
        _foktobeslow: windows_core::BOOL,
    ) -> windows_core::Result<u32> {
        Ok(ECS_ENABLED.0 as u32)
    }

    fn Invoke(
        &self,
        psiitemarray: Ref<'_, IShellItemArray>,
        _pbc: Ref<'_, IBindCtx>,
    ) -> windows_core::Result<()> {
        let paths = collect_selected_paths(psiitemarray.as_ref());
        if paths.is_empty() {
            return Ok(());
        }

        let Some(exe_path) = resolve_app_exe() else {
            return Ok(());
        };

        if let Some(list_file) = write_handoff_file(&paths) {
            launch_app(&exe_path, &list_file);
        }

        Ok(())
    }

    fn GetFlags(&self) -> windows_core::Result<u32> {
        Ok(ECF_DEFAULT.0 as u32)
    }

    fn EnumSubCommands(&self) -> windows_core::Result<IEnumExplorerCommand> {
        Err(E_NOTIMPL.into())
    }
}

fn collect_selected_paths(items: Option<&IShellItemArray>) -> Vec<String> {
    let Some(array) = items else {
        return Vec::new();
    };
    let count = unsafe { array.GetCount().unwrap_or(0) };
    let mut paths = Vec::with_capacity(count as usize);

    for i in 0..count {
        if let Ok(item) = unsafe { array.GetItemAt(i) } {
            if let Ok(pwstr) = unsafe { item.GetDisplayName(SIGDN_FILESYSPATH) } {
                let path = unsafe { pwstr.to_string().unwrap_or_default() };
                unsafe { windows::Win32::System::Com::CoTaskMemFree(Some(pwstr.0 as *const c_void)) };
                if !path.is_empty() {
                    paths.push(path);
                }
            }
        }
    }

    paths
}

fn write_handoff_file(paths: &[String]) -> Option<PathBuf> {
    let base = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir);
    let dir = base.join("ImageResize").join("handoff");
    let _ = fs::create_dir_all(&dir);

    let nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_nanos())
        .unwrap_or(0);
    let pid = std::process::id();
    let file_path = dir.join(format!("selection-{pid}-{nanos}.txt"));

    let mut file = File::create(&file_path).ok()?;
    for p in paths {
        let _ = writeln!(file, "{p}");
    }
    let _ = file.flush();
    Some(file_path)
}

fn resolve_app_exe() -> Option<PathBuf> {
    let raw = DLL_HMODULE.load(Ordering::Relaxed);
    if raw == 0 {
        return None;
    }
    let hmodule = HMODULE(raw as *mut c_void);
    let mut buf = [0u16; MAX_PATH as usize * 2];
    let len = unsafe { GetModuleFileNameW(Some(hmodule), &mut buf) } as usize;
    if len == 0 || len >= buf.len() {
        return None;
    }
    let dll_path = PathBuf::from(OsString::from_wide(&buf[..len]));
    // Check sibling folder first, then walk up up to 3 parent folders (supports versioned shell-ext/<ver>/ subdir!).
    let mut cursor: Option<&Path> = dll_path.parent();
    for _ in 0..4 {
        let Some(dir) = cursor else { break };
        let candidate = dir.join("imageresize.exe");
        if candidate.is_file() {
            return Some(candidate);
        }
        cursor = dir.parent();
    }
    None
}

fn launch_app(exe: &Path, handoff_file: &Path) {
    let cmd = format!(
        "\"{}\" --files-list \"{}\"",
        exe.display(),
        handoff_file.display()
    );
    let mut wide: Vec<u16> = OsString::from(&cmd).encode_wide().chain(Some(0)).collect();
    let si = STARTUPINFOW {
        cb: std::mem::size_of::<STARTUPINFOW>() as u32,
        ..Default::default()
    };
    let mut pi = PROCESS_INFORMATION::default();
    unsafe {
        if CreateProcessW(
            None,
            Some(PWSTR(wide.as_mut_ptr())),
            None,
            None,
            false,
            CREATE_NO_WINDOW,
            None,
            None,
            &si,
            &mut pi,
        )
        .is_ok()
        {
            let _ = windows::Win32::Foundation::CloseHandle(pi.hProcess);
            let _ = windows::Win32::Foundation::CloseHandle(pi.hThread);
        }
    }
}

fn alloc_co_task_str(text: &str) -> windows_core::Result<PWSTR> {
    let wide: Vec<u16> = text.encode_utf16().chain(Some(0)).collect();
    let byte_len = wide.len() * std::mem::size_of::<u16>();
    let mem = unsafe { CoTaskMemAlloc(byte_len) } as *mut u16;
    if mem.is_null() {
        return Err(E_POINTER.into());
    }
    unsafe {
        std::ptr::copy_nonoverlapping(wide.as_ptr(), mem, wide.len());
    }
    Ok(PWSTR(mem))
}
