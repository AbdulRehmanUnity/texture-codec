# Local verification — 2026-12-08

Environment: macOS, Unity 6000.3.19f1, isolated project `/private/tmp/texture-codec-verification`, local package dependency, Android build module. Satiswash and AntiStress were not modified.

Passed:

- Package import and compilation in Unity.
- Candidate collection from a prefab in a nested Resources directory.
- Synthetic 256×256 texture encoding: 660-byte payload. Shipped macOS native library produced exact alpha, correct bottom-left pixel orientation and 48.67 dB visible RGB PSNR. Malformed IVF input was rejected.
- Applying a selection produced a same-size transparent RGBA32 Android import with preserved test sprite geometry.
- Actual `CompressedTextureLoader.Prepare` performed native decode and GPU upload. In-memory replay, disk-cache replay and corrupted-cache fallback reproduced the expected pixels.
- Cache checksum validation rejected corrupt bytes and accepted repaired data.
- Build validation accepted valid data and rejected changed source files and payloads.
- Synthetic Android ARM64 IL2CPP APK build succeeded. Final APK: 12,779,400 bytes; decoder included at `lib/arm64-v8a/libSatiswashArt.so`. This is a smoke build, not a game savings benchmark.
- An attempted iOS build with applied codec data was blocked before shipping unsupported payloads.
- Candidate safety excluded Tight meshes and generated fallback physics shapes, while accepting the safe Full Rect sprite.
- Restore Originals recovered source artwork and the original Android ASTC 6×6 override, including its 512 max texture size.

Reproducible helpers: `Tests~/README.md`, `Tests~/CodecSmoke.cs` and `Tests~/native_smoke.py`. Batch logs are in the isolated test project (`setup.log`, `apply.log`, `verify.log`, `android-build.log`, `ios-gate.log`, `restore.log`, `candidate-safety.log`). The APK is at `.local/texture-codec/smoke.apk` inside that test project.

Not established by these checks: phone runtime/performance, ARMv7 execution, Intel Editor execution, other Unity versions, startup/level loading integration in either game, or actual Satiswash/AntiStress build-size savings. Native Android binaries were reused; their full build sources were not available in the source projects.
