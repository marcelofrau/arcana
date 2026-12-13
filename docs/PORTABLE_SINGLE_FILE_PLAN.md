# Single-file release executables

## Scope

Publish separate self-contained GUI and CLI executables for every release platform and
architecture. The ZIP contains `arcana` and `arcana-cli` (`.exe` on Windows), plus
license and release documentation. Preserve installed application behavior and upgrades.

## Verification gates

- [x] Discover bundled Hawkynt format assemblies without extracting managed assemblies.
- [x] Run the package smoke test and verify a Hawkynt fallback archive on Windows x64.
- [x] Verify Windows CLI output, redirection, exit codes, and process waiting.
- [x] Verify Windows GUI startup and archive arguments.
- [ ] Update Windows installer, Linux package, macOS bundle, release checks, and documentation.
- [ ] Verify each platform on its native runner; report any platform not tested locally.

## Findings

A Windows GUI-subsystem executable cannot serve as a normal shell command: a minimal
`WinExe` waited three seconds and returned 7, but PowerShell returned in 24 ms with no
exit code and CMD also continued immediately. Separate GUI and CLI entry points avoid this.

Single-file publishing makes embedded assemblies' `Assembly.Location` empty. A trial
confirmed that searching the executable directory and the trusted platform assembly list
does not discover bundled Hawkynt assemblies. Generate a manifest of format assembly names
at build time and load them by name.

Native dependencies may be extracted by .NET under `%TEMP%\.net` on Windows or
`$HOME/.net` on Linux and macOS. `DOTNET_BUNDLE_EXTRACT_BASE_DIR` overrides that location.
On the Windows x64 test, GUI startup extracted three native DLLs to a subdirectory of
`%TEMP%\.net\arcana`; the archive itself remained alongside neither dependencies nor DLLs.
Windows x64 and arm64 ZIPs were built. Windows x64 ran the smoke test and GUI archive
opening test. Linux x64 GUI and CLI were cross-published from Windows and executed under
WSL; both opened an AR fallback archive. The Linux packaging script, Windows installer,
macOS packages, and non-native architectures still require native-platform verification.

The first beta release workflow passed tests on Windows, Linux, and macOS. Packaging
passed for both Linux architectures and macOS arm64, but failed in Windows verification
because the runner did not provide `unzip`. The Windows check now uses PowerShell's
ZIP reader instead.

macOS x64 failed while copying into the DMG with `No space left on device`. The log did
not establish whether the host disk or the image was full. Automatic image sizing can
underestimate sparse files, so the script now uses logical file sizes and explicit
headroom. It also logs host disk space. This change still needs a macOS runner test.
See https://github.com/electron-userland/electron-builder/issues/8223.
