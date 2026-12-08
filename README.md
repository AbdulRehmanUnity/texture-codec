# Texture Codec

Independent Unity 6 package extracted from the texture payload pipeline used in Satiswash and AntiStress. It targets Android build size: suitable textures ship as AV1 RGB plus lossless alpha, with same-size placeholders restored before use. Runtime decoding and a bounded decoded-pixel disk cache are included.

Version `0.1.0` is available for integration testing. Review the platform limits and verification results before using it in a production game.

## Install from GitHub

In Unity, open **Window > Package Management > Package Manager**, choose **+ > Install package from Git URL**, and enter:

```text
https://github.com/AbdulRehmanUnity/texture-codec.git
```

Git must be installed and available to Unity. The package is at the repository root; no `?path=` option is needed.

## Install locally

In Unity, open **Window > Package Management > Package Manager**, choose **+ > Install package from disk**, then select this folder's `package.json`:

```text
/Volumes/Gamistan/_UnityProjects/texture-codec/package.json
```

Keep the folder available. Install into a clean test project first. Remove any previous Assets copy and duplicate decoder plugins before installing into a game; see [migration](Documentation~/migration.md).

## Platforms

- Android ARM64 and ARMv7: player decoding libraries included.
- macOS Editor: decoder libraries included for Android-target tests.
- Other targets: no AV1 runtime decoder is included. Restore the selection before building those targets.

The package does not alter textures until you configure and apply a selection. Generated settings, registry and payloads belong to the consuming project, outside the package folder.

## Runtime integration

Prepare the matching Resources prefab path before instantiating or displaying it. Run this from a coroutine:

```csharp
yield return Gamistan.TextureCodec.CompressedTextureLoader.Prepare(
    "Levels/MyLevel",
    () => false);
```

The registry stores metadata only; separate Resources assets load the exact texture references for each group.

Prepare `CompressedTextureLoader.StartupGroup` before showing configured startup textures. Replace the cancellation callback with the loading flow's cancellation condition. A decode/upload failure throws rather than reporting a successfully prepared blank texture; stop the loading flow if preparation fails. Installing the package alone does not wire a game's splash screen or level loader.

## Size and quality

Collection and application currently require a macOS Editor with Android active. Restore originals before recollecting, so candidate sizes are measured from normal imports.

The encoder selects candidates using a visible-pixel quality floor and estimated size gain. Compare real builds to establish savings: native libraries, payloads, platform compression and other assets affect the result. Decoding produces RGBA textures and uses CPU time, temporary memory and optional disk storage; this is not GPU texture compression.

Avoid normal maps, linear/data textures and packed SpriteAtlas textures. Custom atlas builders must exclude codec-listed textures. Sprites must use Full Rect meshes with fallback physics generation disabled; unsafe sprite imports are rejected. Validate any authored outlines and sprite behavior in your game.

## Native dependencies

The historical native library name `SatiswashArt` is retained to match the existing `sw_art_*` ABI. No game scripts or game assets are required. The included [dav1d license](DAV1D-LICENSE.txt) applies to that dependency. Native source included here is the macOS decoder wrapper; Android library build sources are not available in the source projects.

Complete the documented checks and device/build comparisons before adopting the package in a production game.

## Encoding workflow

1. On macOS with the Android build module installed, switch the consuming project to Android. Open **Tools > Texture Codec > Settings** and configure level prefab Resources paths, exclusions and optional startup texture asset paths.
2. Run **Tools > Texture Codec > 1 Collect Candidates**. This writes `.local/texture-codec/candidates.json` in the game project.
3. Create a Python virtual environment outside the package, install `Tools~/requirements.txt`, and run the encoder from the game project's root:

   ```sh
   /path/to/venv/bin/python -I /path/to/texture-codec/Tools~/encode.py --floor 41 --gain 2.0
   ```

   Replace `/path/to/texture-codec` with the installed package folder (use Package Manager to locate it). Run from the consuming project root, or pass `--project /path/to/unity-project`.

   `--floor` controls visible-pixel PSNR and `--gain` sets the minimum estimated size improvement. PyAV must provide `libaom-av1` encoding and AV1 decoding support.
4. Run **Tools > Texture Codec > 3 Apply Selection**. This creates `Assets/Resources/TextureCodec/Registry.asset`, payloads under `Assets/Resources/TextureCodec/Payloads`, per-group reference assets under `Assets/Resources/TextureCodec/Groups`, and project-local import state under `Assets/TextureCodecData`.
5. Integrate runtime preparation and validate an Android build on a device.

Use **Tools > Texture Codec > Restore Originals** before removing it or building an unsupported target. Keep its saved importer state until restoration has completed. Do not delete only the codec list: placeholders and Android format overrides require reimport/restoration.

See [local verification results](Documentation~/verification-results.md), [testing guidance](Documentation~/testing.md) and [migration notes](Documentation~/migration.md) before using the package in an existing game.
