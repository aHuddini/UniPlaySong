# GME (Game Music Emu) Build & Source Pin

UniPlaySong bundles the unmodified upstream `gme.dll` for retro chiptune playback. This document records which upstream version we ship, how it's built, and how to reproduce it from source — sufficient for LGPL §6 source-availability compliance.

## Source Pin

| Property | Value |
|---|---|
| Upstream repo | https://github.com/libgme/game-music-emu |
| Pinned release | `0.6.6` (2026-11-28) |
| Tarball (committed) | `lib/source/libgme-0.6.6-src.tar.gz` — the release's own source asset, unmodified |
| Tarball SHA-256 | `e24407e28b0f9cff49fe725c9b5f71c0d6afd85176e907a3413188dc8dc142b7` |
| `gme.dll` SHA-256 | `c88995fb44d8bc1a60656e3601fcdf4fe43ad7c97c82547f93598233ec432809` (236,032 bytes) |

The tarball is committed alongside this repo so the source remains available to UPS users even if upstream becomes unreachable.

**Upgrading:** before swapping the DLL, render a few seconds of every chiptune format through the old and the new one
from a 32-bit process and compare. 1815b97 → 0.6.6 (2026-12-01) gave bit-identical output, lengths and render times on
54 files (NSF, HES, VGM, VGZ, SPC), and kept every export plus `gme_sp2_type`. 0.6.6 also turned the reserved `i5` of
`gme_info_t` into `isUtf8` at the same offset, so the struct layout `GmeNative.cs` reads is unchanged.

## Build Configuration

| Option | Value |
|---|---|
| Architecture | x86 (32-bit, required by Playnite) |
| `GME_YM2612_EMU` | `Nuked` (LGPL-safe core, not the MAME variant) |
| `BUILD_SHARED_LIBS` / `GME_BUILD_SHARED` | `ON` (static, examples and tests off) |
| C runtime | Dynamic (`/MD`, CMake's default): imports `MSVCP140` / `VCRUNTIME140`, as every earlier build did |
| zlib | Linked against the x86 `z.dll` shipped beside it (zlib 1.3.2, built per [DLL-README](../../../src/Audio/Native/RetroChiptune/DLL-README.md)) |
| Compiler | MSVC (Visual Studio 2022 build tools) |

Output: `gme.dll` (~231 KB) plus `z.dll` (zlib 1.3.2, ~77 KB) for `.vgz` decompression.

## Reproducing the Build

```powershell
# 1. Verify the source tarball matches our pinned hash
$expected = "e24407e28b0f9cff49fe725c9b5f71c0d6afd85176e907a3413188dc8dc142b7"
$actual = (Get-FileHash -Algorithm SHA256 lib/source/libgme-0.6.6-src.tar.gz).Hash.ToLower()
if ($actual -ne $expected) { throw "GME source tarball hash mismatch" }

# 2. Extract
mkdir -Force build/gme
tar -xzf lib/source/libgme-0.6.6-src.tar.gz -C build/gme
cd build/gme/libgme-0.6.6

# 3. Configure + build (x86, Nuked YM2612, linked to an x86 zlib install)
cmake -B build -A Win32 -DBUILD_SHARED_LIBS=ON -DGME_BUILD_SHARED=ON -DGME_BUILD_STATIC=OFF `
  -DGME_BUILD_EXAMPLES=OFF -DGME_BUILD_TESTING=OFF -DGME_YM2612_EMU=Nuked `
  -DGME_ZLIB=ON -DZLIB_ROOT=C:/Projects/zlib-build/install-x86
cmake --build build --config Release

# 4. Output: build/gme/Release/gme.dll. Check: dumpbin /dependents lists z.dll, dumpbin /headers says 14C (x86).
```

To use your rebuilt DLL: copy it over `src/Audio/Native/RetroChiptune/gme.dll`, rebuild UPS, repackage.

## License Compatibility

GME is **LGPL v2.1+**, UPS is **MIT**. Combined legitimately because:

1. `gme.dll` is **dynamically linked** via P/Invoke — not statically linked into `UniPlaySong.dll`.
2. The LGPL'd source is available: archived in this repo (`lib/source/`) and upstream at the pinned commit.
3. Recipients can replace `gme.dll` with their own build matching the `gme_*` API in `Audio/GmeNative.cs`.
4. License notices preserved in [`NOTICES.txt`](../../../NOTICES.txt) (bundled in the `.pext`).
5. The Nuked YM2612 emulator is itself LGPL — explicitly NOT the MAME-derived option (which is GPL and would be incompatible).
