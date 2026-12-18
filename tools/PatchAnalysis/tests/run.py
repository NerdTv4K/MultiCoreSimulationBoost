"""Exercise the analyzer in CS1's x64 Mono without starting the game."""
from ctypes import CDLL, POINTER, c_char_p, c_int, c_void_p
from pathlib import Path
import argparse
import os
import shutil
import subprocess
import sys
import tempfile


def run_mono(game):
    mono = CDLL(str(game / "Cities_Data/Mono/mono.dll"))

    def bind(name, result, *args):
        fn = getattr(mono, name)
        fn.restype = result
        fn.argtypes = args
        return fn

    p, s, i = c_void_p, c_char_p, c_int
    bind("mono_set_dirs", None, s, s)(
        str(game / "Mono/lib").encode(), str(game / "Mono/etc").encode()
    )
    bind("mono_set_assemblies_path", None, s)(str(Path.cwd()).encode())
    domain = bind("mono_jit_init_version", p, s, s)(b"PatchReportTests", b"v2.0.50727")
    if not domain:
        raise RuntimeError("Mono initialization failed")
    try:
        exe = b"Test.exe"
        asm = bind("mono_domain_assembly_open", p, p, s)(domain, exe)
        if not asm:
            raise RuntimeError("Cannot load the test assembly")
        main = bind("mono_jit_exec", i, p, p, i, POINTER(s))
        return main(domain, asm, 1, (s * 2)(exe, None))
    finally:
        bind("mono_jit_cleanup", None, p)(domain)


def build_and_run(steamapps, expanded):
    game = steamapps / "common/Cities_Skylines"
    managed = game / "Cities_Data/Managed"
    workshop = steamapps / "workshop/content/255710/2040656402"
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    tests = Path(__file__).resolve().parent
    sources = sorted(f for f in tests.parent.glob("*.cs") if f.name != "PatchReport.cs")
    refs = ["mscorlib", "System", "System.Core", "Assembly-CSharp", "ColossalManaged",
            "ICities", "UnityEngine", "CitiesHarmony.Harmony"]
    deps = ["Assembly-CSharp-firstpass", "System.Xml", "System.Configuration",
            "System.Security", "Mono.Security"]

    with tempfile.TemporaryDirectory(prefix="watki-report-") as tmp:
        for name in refs + deps:
            folder = managed
            if name == "CitiesHarmony.Harmony":
                folder = workshop
            elif expanded and name in ("Assembly-CSharp", "ICities"):
                folder = expanded
            shutil.copyfile(folder / (name + ".dll"), Path(tmp) / (name + ".dll"))
        subprocess.run(
            [compiler, "/nologo", "/noconfig", "/nostdlib+", "/optimize+", "/out:Test.exe",
             *["/r:" + n + ".dll" for n in refs], *sources, tests / "Offline.cs"],
            cwd=tmp, check=True,
        )
        # Run in a child process so the fixture DLLs can be removed after Mono exits.
        subprocess.run([sys.executable, Path(__file__).resolve(), "--mono", game],
                       cwd=tmp, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("steamapps", type=Path)
    parser.add_argument("--expanded", type=Path, help="Expanded Assembly-CSharp and ICities directory")
    parser.add_argument("--mono", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args()
    if args.mono:
        sys.exit(run_mono(args.steamapps))
    build_and_run(args.steamapps.resolve(), args.expanded)
