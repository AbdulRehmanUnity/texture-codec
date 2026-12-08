# Testing before publication

Run checks in an isolated Unity project with the Android module installed. Use Unity 6000.3.19f1 for the initial verification and keep its batch-mode log. The package targets Unity 6; other versions need their own check.

The `Tests~` folder contains development verification helpers and is ignored by Unity during normal package import. Follow its harness instructions when running the local smoke tests.

## Integration acceptance

- Install from disk into a project without the original codec scripts or plugins. Confirm clean compilation.
- Configure one synthetic texture and one real representative texture in a Resources prefab group.
- Collect, encode and apply. Confirm source PNG/JPG files and Unity asset identities remain unchanged, while Android imports use the expected same-size placeholders.
- Prepare the group before showing it. Compare orientation, alpha, borders and visible RGB against the source; verify all selected textures finish successfully.
- Check replay, disk-cache use, corrupt-cache recovery, cancellation, low-memory behavior and large groups on a device.
- Change a source texture or remove/corrupt a payload. Building must reject stale or incomplete data.
- Restore and confirm original Android importer settings and normal artwork return. Remove the package only after restoring.
- Build an unsupported target only with the selection restored. Check that it uses original textures and includes no codec payloads.

## Measure build savings

Use identical Unity versions, target settings, scenes and content for the baseline and codec build. Compare final APK/AAB artifacts and packed-asset reports, including native-library overhead. Do not infer real download savings directly from source image size or synthetic test ratios.

Check startup and level-load time, peak memory and device disk storage separately. AV1 payload reduction does not imply lower GPU texture memory.

## Existing projects

Test the standalone package in copies of Satiswash and AntiStress before replacing their embedded integrations. Their existing level-loading calls, custom atlas builders, sprite meshes and physics-shape consumers require game-specific verification. The independent extraction does not itself establish those game integrations are safe to replace.
