using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Gamistan.TextureCodec.Editor
{
    public sealed class TextureCodecImportHook : AssetPostprocessor
    {
        #region Built-in Method
        public override uint GetVersion() => 4;
        private void OnPreprocessTexture()
        {
            if (Applies(context, assetPath))
            {
                context.DependsOnSourceAsset(TextureCodecBuild.ListPath);
            }
        }
        private void OnPostprocessTexture(Texture2D texture)
        {
            if (!Applies(context, assetPath))
            {
                return;
            }
            for (int mip = 0; mip < texture.mipmapCount; mip++)
            {
                int width = Mathf.Max(1, texture.width >> mip);
                int height = Mathf.Max(1, texture.height >> mip);
                texture.SetPixels32(new Color32[width * height], mip);
            }
            texture.Apply(false);
        }
        #endregion

        #region Codec List
        private static HashSet<string> list;
        private static string listContent;
        private static HashSet<string> List
        {
            get
            {
                string content = File.Exists(TextureCodecBuild.ListPath) ? File.ReadAllText(TextureCodecBuild.ListPath) : string.Empty;
                if (list != null && listContent == content)
                {
                    return list;
                }
                listContent = content;
                list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    list.Add(line.Trim());
                }
                return list;
            }
        }
        private static bool Applies(AssetImportContext importContext, string path)
        {
            return importContext != null && importContext.selectedBuildTarget == BuildTarget.Android && List.Contains(path);
        }
        internal static void Reset()
        {
            list = null;
            listContent = null;
        }
        // Cross-assembly API: custom SpriteAtlas builders must exclude codec textures.
        public static bool IsListed(string path) => List.Contains(path);
        #endregion
    }
}
