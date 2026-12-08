using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Gamistan.TextureCodec.Editor
{
    public sealed class TextureCodecSettings : ScriptableObject
    {
        #region Built-in Method
        #endregion

        #region Project Configuration
        internal const string AssetPath = "Assets/TextureCodecData/TextureCodecSettings.asset";
        [SerializeField] private string[] levelPrefabResourcePaths = Array.Empty<string>();
        [SerializeField] private string[] skipPathContains = { "/Plugins/", "/TextMesh Pro/", "/Editor/" };
        [SerializeField] private string[] includePathPrefixes = Array.Empty<string>();
        [SerializeField] private string[] startupTextures = Array.Empty<string>();
        [SerializeField] private string[] excludedLevelContains = Array.Empty<string>();
        internal string[] LevelPaths => levelPrefabResourcePaths ?? Array.Empty<string>();
        internal string[] SkipPaths => skipPathContains ?? Array.Empty<string>();
        internal string[] IncludePaths => includePathPrefixes ?? Array.Empty<string>();
        internal string[] StartupTextures => startupTextures ?? Array.Empty<string>();
        internal string[] ExcludedLevels => excludedLevelContains ?? Array.Empty<string>();
        internal static TextureCodecSettings Load()
        {
            var settings = AssetDatabase.LoadAssetAtPath<TextureCodecSettings>(AssetPath);
            if (settings != null)
            {
                return settings;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            settings = CreateInstance<TextureCodecSettings>();
            AssetDatabase.CreateAsset(settings, AssetPath);
            AssetDatabase.SaveAssets();
            return settings;
        }
        [MenuItem("Tools/Texture Codec/Settings")]
        private static void SelectSettings()
        {
            Selection.activeObject = Load();
            EditorGUIUtility.PingObject(Selection.activeObject);
        }
        #endregion
    }
}
