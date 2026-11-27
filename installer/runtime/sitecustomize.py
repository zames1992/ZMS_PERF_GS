"""Let native graphics libraries find their companion DLLs on Unicode paths."""
import ctypes
from ctypes import wintypes
from pathlib import Path
import sys


def _short_package_path():
    packages = Path(__file__).parent / "site-packages"
    if str(packages).isascii():
        return

    # Expand only the non-ASCII components. GetShortPathNameW on the whole
    # path can fail for an otherwise readable file beneath a protected folder.
    class FindData(ctypes.Structure):
        _fields_ = [
            ("attributes", wintypes.DWORD),
            ("creation", wintypes.FILETIME), ("access", wintypes.FILETIME), ("write", wintypes.FILETIME),
            ("length_high", wintypes.DWORD), ("length_low", wintypes.DWORD),
            ("reserved_0", wintypes.DWORD), ("reserved_1", wintypes.DWORD),
            ("name", wintypes.WCHAR * 260), ("alternate_name", wintypes.WCHAR * 14),
        ]

    kernel = ctypes.WinDLL("kernel32", winmode=0x800)
    kernel.FindFirstFileW.argtypes = (wintypes.LPCWSTR, ctypes.POINTER(FindData))
    kernel.FindFirstFileW.restype = wintypes.HANDLE
    kernel.FindClose.argtypes = (wintypes.HANDLE,)
    candidate = Path(packages.anchor)
    for name in packages.parts[1:]:
        if not name.isascii():
            info = FindData()
            handle = kernel.FindFirstFileW(str(candidate / name), ctypes.byref(info))
            if handle == ctypes.c_void_p(-1).value:
                return
            kernel.FindClose(handle)
            name = info.alternate_name
            if not name or not name.isascii():
                return
        candidate /= name
    # The alias names precisely the same bundled files. A volume without DOS
    # aliases continues using the regular Python path and Vulkan renderer.
    sys.path[:] = [str(candidate) if Path(value) == packages else value for value in sys.path]


_short_package_path()
