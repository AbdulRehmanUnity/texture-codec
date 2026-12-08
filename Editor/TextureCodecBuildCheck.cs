using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Gamistan.TextureCodec.Editor
{
    public sealed class TextureCodecBuildCheck : IPreprocessBuildWithReport
    {
        #region Built-in Method
        public int callbackOrder => -150;
        public void OnPreprocessBuild(BuildReport report)
        {
            var registry = AssetDatabase.LoadAssetAtPath<CompressedTextureRegistry>(TextureCodecBuild.RegistryPath);
            var listed = File.Exists(TextureCodecBuild.ListPath)
                ? File.ReadAllLines(TextureCodecBuild.ListPath).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray()
                : Array.Empty<string>();
            bool hasPayloads = Directory.Exists(TextureCodecBuild.PayloadDir) && Directory.GetFiles(TextureCodecBuild.PayloadDir, "*.bytes").Length > 0;
            if (report.summary.platform != BuildTarget.Android)
            {
                if (hasPayloads || listed.Length > 0 || registry != null)
                {
                    throw new BuildFailedException("TextureCodec supports Android builds only. Run Tools > Texture Codec > Restore Originals before building another platform; this removes otherwise unused AV1 payloads.");
                }
                return;
            }
            if (registry == null)
            {
                if (listed.Length > 0 || hasPayloads)
                {
                    throw new BuildFailedException("TextureCodec: generated data exists without a registry. Apply the selection or Restore Originals.");
                }
                return;
            }
            var errors = new List<string>();
            var registered = new HashSet<string>(registry.entries.Select(entry => entry.sourcePath));
            if (!registered.SetEquals(listed))
            {
                errors.Add("codec list and registry do not match; re-Apply selection");
            }
            var groupedIds = new HashSet<int>();
            foreach (var group in registry.levels)
            {
                var refs = Resources.Load<CompressedTextureLevelRefs>(group.refsPath);
                if (refs == null || refs.textures.Length != group.entries.Length)
                {
                    errors.Add("missing or invalid group texture references: " + group.prefabResourcePath);
                    continue;
                }
                for (int index = 0; index < group.entries.Length; index++)
                {
                    int id = group.entries[index];
                    groupedIds.Add(id);
                    if (id < 0 || id >= registry.entries.Length || refs.textures[index] == null ||
                        AssetDatabase.GetAssetPath(refs.textures[index]) != registry.entries[id].sourcePath)
                    {
                        errors.Add("invalid group texture reference: " + group.prefabResourcePath);
                    }
                }
            }
            if (!groupedIds.SetEquals(Enumerable.Range(0, registry.entries.Length)))
            {
                errors.Add("registry contains ungrouped texture entries");
            }
            var expectedPayloads = new HashSet<string>(registry.entries.Select(entry => "Assets/Resources/" + entry.payload + ".bytes"));
            if (Directory.Exists(TextureCodecBuild.PayloadDir) && Directory.GetFiles(TextureCodecBuild.PayloadDir, "*.bytes")
                .Any(path => !expectedPayloads.Contains(path.Replace('\\', '/'))))
            {
                errors.Add("unregistered payloads exist; re-Apply selection");
            }
            foreach (var entry in registry.entries)
            {
                ValidateEntry(entry, errors);
            }
            if (errors.Count > 0)
            {
                throw new BuildFailedException("TextureCodec:\n" + string.Join("\n", errors));
            }
        }
        #endregion

        #region Source and Payload Integrity
        private static void ValidateEntry(CompressedTextureRegistry.Entry entry, List<string> errors)
        {
            if (string.IsNullOrEmpty(entry.sourcePath) || !File.Exists(entry.sourcePath))
            {
                errors.Add("missing source: " + entry.sourcePath);
                return;
            }
            string expected = "TextureCodec/Payloads/" + AssetDatabase.AssetPathToGUID(entry.sourcePath);
            if (entry.payload != expected)
            {
                errors.Add("invalid payload path: " + entry.sourcePath);
                return;
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.sourcePath);
            var importer = AssetImporter.GetAtPath(entry.sourcePath) as TextureImporter;
            if (texture == null || importer == null ||
                texture.width != entry.width || texture.height != entry.height)
            {
                errors.Add("texture reference or dimensions changed: " + entry.sourcePath);
                return;
            }
            if (!importer.sRGBTexture || importer.textureShape != TextureImporterShape.Texture2D ||
                importer.alphaSource != TextureImporterAlphaSource.FromInput ||
                importer.isReadable != entry.keepReadable || (texture.mipmapCount > 1) != entry.mipmaps ||
                (importer.textureType != TextureImporterType.Default && importer.textureType != TextureImporterType.Sprite) ||
                (importer.textureType == TextureImporterType.Sprite && !TextureCodecBuild.SpriteImportIsSafe(importer, entry.sourcePath)))
            {
                errors.Add("unsupported texture import settings: " + entry.sourcePath);
            }
            var android = importer.GetPlatformTextureSettings("Android");
            if (!android.overridden || android.format != TextureImporterFormat.RGBA32)
            {
                errors.Add("Android placeholder must use RGBA32: " + entry.sourcePath);
            }
            string path = "Assets/Resources/" + entry.payload + ".bytes";
            if (!File.Exists(path))
            {
                errors.Add("missing payload: " + path);
            }
            else if (TextureCodecBuild.Sha256(path) != entry.payloadSha256 || TextureCodecBuild.Sha256(entry.sourcePath) != entry.sourceSha256)
            {
                errors.Add("stale or changed source/payload: " + entry.sourcePath);
            }
            else
            {
                try
                {
                    TextureCodecBuild.ValidatePayload(path);
                }
                catch (Exception exception)
                {
                    errors.Add(exception.Message);
                }
            }
        }
        #endregion
    }
}
