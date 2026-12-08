# Migration from an Assets copy

The independent package uses the `Gamistan.TextureCodec` namespace and assembly names. Do not install it beside an existing `Assets/0_XtraPkgs/TextureCodec` copy: duplicate types and native plugins will conflict.

Back up or commit the game project before migrating. Complete testing in a copy first.

1. Record your existing settings, codec list, generated registry, payloads and Android texture importer settings.
2. Restore codec-managed textures using the old pipeline before removing it. Old versions may have changed the Android format to RGBA32 without saving the previous settings: restore those settings from version control or your own recorded import settings.
3. Remove the old codec scripts and its duplicate native plugins, then install this package using Package Manager's **Install package from disk** and this package's `package.json`.
4. Configure the new settings and regenerate candidates, payloads and registry. Keep generated settings and payloads inside the game project's `Assets` folder. The installed package directory may be read-only.
5. Call `CompressedTextureLoader.Prepare` before showing each configured group. Startup textures require preparation before their first visible use as well.
6. Confirm original sprite GUIDs, rectangles, borders, pivots and physics shapes still match. Exclude codec-managed textures from custom sprite-atlas builders; do not pack blank placeholders.
7. Compare an actual Android build against a baseline and test on a device before replacing the original integration.

No Satiswash or AntiStress project is changed by creating this package. The package does not migrate scene wiring, level navigation, custom atlas builders or the separate VehicleArt multi-frame artwork system.

## Platform and size boundaries

AV1 payloads reduce the bytes shipped for suitable textures. Runtime decoding produces RGBA pixels; it does not provide ASTC's compressed GPU memory footprint. It also adds decode time, native library size and a disk cache. Some textures will not be worth converting.

The bundled player decoder targets Android ARM64 and ARMv7. macOS Editor libraries support local testing. There is no iOS, Windows Editor, Linux Editor, WebGL or Android x86 decoder in this extraction. Unsupported targets must retain their normal texture imports and must not ship unused generated payloads.

The native library keeps the historical `SatiswashArt` filename and `sw_art_*` ABI for binary compatibility. It is a codec dependency, not a dependency on the Satiswash game. dav1d redistribution notices are included in the package.
