"""Exercise the released DLL under Stick Fight's bundled Unity Mono without starting the game."""

import ctypes as c
import os
import sys
import tempfile
from pathlib import Path

game = Path(sys.argv[1]).resolve()
mono = game / "StickFight_Data/Mono"
managed = game / "StickFight_Data/Managed"
core = game / "BepInEx/core"
root = Path(__file__).resolve().parents[1]
host = root / "obj" / ("LinkHost.exe" if len(sys.argv) > 2 else "MonoCheck.exe")
dll = root / "bin/Release/net35/stick.plugins.dglab.dll"
os.environ["MONO_PATH"] = os.pathsep.join(map(str, [managed, core]))
c.windll.kernel32.SetErrorMode(3)
loader = os.add_dll_directory(str(mono))
posix = c.CDLL(str(mono / "MonoPosixHelper.dll"))
lib = c.CDLL(str(mono / "mono.dll"))


def fn(name, ret, *args):
    method = getattr(lib, name)
    method.argtypes = args
    method.restype = ret
    return method


P, S = c.c_void_p, c.c_char_p
with tempfile.TemporaryDirectory() as temp:
    if len(sys.argv) == 2:
        os.environ["DGLAB_WAVE_FILE"] = str(Path(temp) / "waves.json")
    fn("mono_set_dirs", None, S, S)(str(managed).encode(), str(mono / "etc").encode())
    fn("mono_set_assemblies_path", None, S)(os.environ["MONO_PATH"].encode())
    fn("mono_config_parse", None, S)(None)
    domain = fn("mono_jit_init_version", P, S, S)(b"MonoCheck", b"v2.0.50727")
    assert domain
    assembly = fn("mono_domain_assembly_open", P, P, S)(domain, str(host).encode())
    assert assembly
    args = [str(host), *(sys.argv[2:] or [str(dll)])]
    argv = (S * (len(args) + 1))(*(a.encode() for a in args), None)
    code = fn("mono_jit_exec", c.c_int, P, P, c.c_int, c.POINTER(S))(
        domain, assembly, len(args), argv
    )
    sys.exit(code)
