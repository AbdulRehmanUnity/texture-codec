# Isolated smoke verification

Use a disposable Unity 6000.3.19f1 project with the package installed through a local `file:` dependency. Do not copy this harness into a production project: it creates synthetic assets and changes build settings. Copy `CodecSmoke.cs` into that project's `Assets/Editor` directory.

Run Unity with `-batchmode -projectPath <project> -buildTarget Android -executeMethod CodecSmoke.Setup -quit -logFile <log>`. It creates a 256x256 gradient sprite, a nested Resources prefab, settings, and candidate data. Install `Tools~/requirements.txt` in a separate Python environment and run the encoder with `--project <project> --jobs 1`.

From the disposable project root, run `python <package>/Tests~/native_smoke.py <package>` on macOS to compare the shipped native decoder output to source alpha, orientation, and RGB quality. Then run Unity batch entry points in order:

1. `CodecSmoke.Apply`: checks transparent Android RGBA32 placeholder, dimensions, and sprite geometry.
2. `CodecSmoke.Verify`: checks actual native decode/GPU upload, memory and disk replay, corrupted-cache fallback, cache checksum handling, and source/payload integrity rejection. Omit `-nographics` for this step.
3. `CodecSmoke.BuildAndroid`: optional ARM64 IL2CPP APK build with the installed Android toolchain.
4. `CodecSmoke.UnsupportedBuild` with `-buildTarget iOS`: confirms the unsupported-platform build gate rejects applied codec data. Its expected build errors are intentional.
5. `CodecSmoke.Restore` with `-buildTarget Android`: checks original pixels and original Android override restoration.
6. `CodecSmoke.CandidateSafety`: verifies Tight sprites and generated fallback physics shapes are rejected, and safe Full Rect sprites are accepted.

Success messages begin `CODEC_SMOKE_` or `NATIVE_SMOKE_`. These synthetic tests do not establish phone performance, game compatibility, or real game download-size savings.
