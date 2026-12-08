using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace Gamistan.TextureCodec.Editor
{
    public static class TextureCodecBuild
    {
        #region Built-in Method
        #endregion

        #region Pipeline Data
        internal const string ListPath = "Assets/TextureCodecData/codec-list.txt";
        internal const string RegistryPath = "Assets/Resources/TextureCodec/Registry.asset";
        internal const string PayloadDir = "Assets/Resources/TextureCodec/Payloads";
        internal const string GroupsDir = "Assets/Resources/TextureCodec/Groups";
        private const string WorkDir = ".local/texture-codec";
        private const string BackupPath = "Assets/TextureCodecData/importer-backups.json";
        [Serializable]
        private sealed class Candidate
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal string path;
            [SerializeField] internal string guid;
            [SerializeField] internal int width;
            [SerializeField] internal int height;
            [SerializeField] internal bool mipmaps;
            [SerializeField] internal bool readable;
            [SerializeField] internal bool sprite;
            [SerializeField] internal long storageBytes;
            [SerializeField] internal string[] levels;
            #endregion
        }
        [Serializable]
        private sealed class CandidateList
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal Candidate[] items = Array.Empty<Candidate>();
            #endregion
        }
        [Serializable]
        private sealed class Selected
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal string path;
            [SerializeField] internal string guid;
            [SerializeField] internal string payload;
            [SerializeField] internal string sha256;
            [SerializeField] internal int width;
            [SerializeField] internal int height;
            #endregion
        }
        [Serializable]
        private sealed class SelectedList
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal Selected[] items = Array.Empty<Selected>();
            #endregion
        }
        [Serializable]
        private sealed class ImportBackup
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal string path;
            [SerializeField] internal string guid;
            [SerializeField] internal TextureImporterPlatformSettings android;
            #endregion
        }
        [Serializable]
        private sealed class BackupList
        {
            #region Built-in Method
            #endregion
            #region Data
            [SerializeField] internal ImportBackup[] items = Array.Empty<ImportBackup>();
            #endregion
        }
        #endregion

        #region Candidate Collection
        [MenuItem("Tools/Texture Codec/1 Collect Candidates")]
        public static void Collect()
        {
            RequireAndroid();
            if (File.Exists(ListPath) && File.ReadAllLines(ListPath).Any(line => !string.IsNullOrWhiteSpace(line)))
            {
                throw new InvalidOperationException("Restore originals before collecting again so sizes are measured from original imports.");
            }
            var settings = TextureCodecSettings.Load();
            var prefabs = new Dictionary<string, string>();
            foreach (string group in settings.LevelPaths)
            {
                if (ExcludedLevel(settings, group))
                {
                    continue;
                }
                var prefab = Resources.Load<GameObject>(group);
                string path = AssetDatabase.GetAssetPath(prefab);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Decode group must resolve to a prefab under Assets: " + group);
                }
                prefabs[path] = group;
            }
            var roots = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToList();
            roots.AddRange(AssetDatabase.GetAllAssetPaths().Where(path =>
                path.Contains("/Resources/") && !path.Contains("/Editor/") &&
                !prefabs.ContainsKey(path) && !AssetDatabase.IsValidFolder(path) &&
                !path.StartsWith(PayloadDir + "/", StringComparison.Ordinal) &&
                !path.StartsWith(GroupsDir + "/", StringComparison.Ordinal) && path != RegistryPath));
            var blocked = new HashSet<string>(AssetDatabase.GetDependencies(roots.ToArray(), true));
            var atlasFolders = new List<string>();
            foreach (string atlas in AssetDatabase.FindAssets("t:SpriteAtlas").Select(AssetDatabase.GUIDToAssetPath))
            {
                blocked.UnionWith(AssetDatabase.GetDependencies(atlas, true));
                atlasFolders.AddRange(AssetDatabase.GetDependencies(atlas, false).Where(AssetDatabase.IsValidFolder));
            }
            var groups = new Dictionary<string, List<string>>();
            foreach (var prefab in prefabs)
            {
                foreach (string dependency in AssetDatabase.GetDependencies(prefab.Key, true))
                {
                    if (!groups.TryGetValue(dependency, out var paths))
                    {
                        paths = new List<string>();
                        groups.Add(dependency, paths);
                    }
                    paths.Add(prefab.Value);
                }
            }
            var items = new List<Candidate>();
            foreach (var group in groups)
            {
                string path = group.Key;
                bool included = settings.IncludePaths.Any(prefix => !string.IsNullOrEmpty(prefix) && path.StartsWith(prefix, StringComparison.Ordinal));
                if (blocked.Contains(path) || (!included && settings.SkipPaths.Any(part => !string.IsNullOrEmpty(part) && path.Contains(part))) ||
                    atlasFolders.Any(folder => path.StartsWith(folder + "/", StringComparison.Ordinal)))
                {
                    continue;
                }
                var candidate = CreateCandidate(path, group.Value.Distinct().ToArray());
                if (candidate != null)
                {
                    items.Add(candidate);
                }
            }
            foreach (string path in settings.StartupTextures.Distinct())
            {
                // Startup opt-in still cannot override atlas safety or unsupported texture types.
                if (atlasFolders.Any(folder => path.StartsWith(folder + "/", StringComparison.Ordinal)) ||
                    AssetDatabase.FindAssets("t:SpriteAtlas").Select(AssetDatabase.GUIDToAssetPath)
                    .Any(atlas => AssetDatabase.GetDependencies(atlas, true).Contains(path)))
                {
                    throw new InvalidOperationException("Startup texture belongs to a SpriteAtlas: " + path);
                }
                var candidate = CreateCandidate(path, new[] { CompressedTextureLoader.StartupGroup });
                if (candidate == null)
                {
                    throw new InvalidOperationException("Unsupported startup texture: " + path);
                }
                items.RemoveAll(item => item.path == path);
                items.Add(candidate);
            }
            Directory.CreateDirectory(WorkDir);
            File.WriteAllText(WorkDir + "/candidates.json", JsonUtility.ToJson(new CandidateList { items = items.ToArray() }, true));
            Debug.Log("TextureCodec: collected " + items.Count + " candidates. Run the package's Tools~/encode.py from this project's root.");
        }
        private static Candidate CreateCandidate(string path, string[] groups)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return null;
            }
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg" && extension != ".tga")
            {
                return null;
            }
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null || importer.textureShape != TextureImporterShape.Texture2D || !importer.sRGBTexture ||
                importer.alphaSource != TextureImporterAlphaSource.FromInput ||
                (importer.textureType != TextureImporterType.Default && importer.textureType != TextureImporterType.Sprite))
            {
                return null;
            }
            // Tight meshes and generated physics shapes derive from pixels that are removed by placeholder imports.
            // Require Full Rect sprites and explicit physics shapes; preserve their importer metadata untouched.
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null || texture.width < 128 || texture.height < 128)
            {
                return null;
            }
            if (importer.textureType == TextureImporterType.Sprite && !SpriteImportIsSafe(importer, path))
            {
                Debug.LogWarning("TextureCodec: skipped sprite with tight mesh or generated physics shape: " + path);
                return null;
            }
            var method = typeof(EditorWindow).Assembly.GetType("UnityEditor.TextureUtil")?.GetMethod(
                "GetStorageMemorySizeLong", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            long bytes = method != null ? (long)method.Invoke(null, new object[] { texture }) : 0;
            if (bytes <= 0)
            {
                return null;
            }
            return new Candidate
            {
                path = path,
                guid = AssetDatabase.AssetPathToGUID(path),
                width = texture.width,
                height = texture.height,
                mipmaps = texture.mipmapCount > 1,
                readable = importer.isReadable,
                sprite = importer.textureType == TextureImporterType.Sprite,
                storageBytes = bytes,
                levels = groups
            };
        }
        internal static bool SpriteImportIsSafe(TextureImporter importer, string path)
        {
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.spriteMeshType != SpriteMeshType.FullRect)
            {
                return false;
            }
            // Reject generated outlines by default. Source games have custom physics-outline baking;
            // independent projects must explicitly disable fallback generation or author outlines.
            var serialized = new SerializedObject(importer);
            var fallback = serialized.FindProperty("m_SpriteGenerateFallbackPhysicsShape");
            return fallback != null && !fallback.boolValue;
        }
        internal static bool ExcludedLevel(TextureCodecSettings settings, string group)
        {
            if (group == CompressedTextureLoader.StartupGroup)
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(group) || settings.ExcludedLevels.Any(part => !string.IsNullOrEmpty(part) && group.Contains(part)))
            {
                return true;
            }
            var prefab = Resources.Load<GameObject>(group);
            bool missing = prefab == null || !AssetDatabase.GetAssetPath(prefab).EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
            if (missing)
            {
                Debug.LogWarning("TextureCodec: configured Resources prefab could not be found: " + group);
            }
            return missing;
        }
        private static void RequireAndroid()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                throw new InvalidOperationException("Switch the active build target to Android before collecting or applying Texture Codec data.");
            }
#if !UNITY_EDITOR_OSX
            throw new PlatformNotSupportedException("This package includes an Editor decoder only for macOS. Applying placeholders on this Editor platform is unsupported.");
#endif
        }
        #endregion

        #region Selection Application
        [MenuItem("Tools/Texture Codec/3 Apply Selection")]
        public static void Apply()
        {
            RequireAndroid();
            var settings = TextureCodecSettings.Load();
            var candidates = JsonUtility.FromJson<CandidateList>(File.ReadAllText(WorkDir + "/candidates.json")).items.ToDictionary(item => item.path);
            var selected = JsonUtility.FromJson<SelectedList>(File.ReadAllText(WorkDir + "/selected.json")).items;
            var entries = new List<CompressedTextureRegistry.Entry>();
            var levels = new Dictionary<string, List<int>>();
            var backups = LoadBackups().ToDictionary(item => item.guid);
            var selectedPaths = new HashSet<string>();
            // Validate every item before changing a single importer or registry.
            foreach (var item in selected)
            {
                if (!candidates.TryGetValue(item.path, out var candidate) || !candidate.levels.Any(group => !ExcludedLevel(settings, group)))
                {
                    throw new InvalidOperationException("Selection is stale; collect and encode again: " + item.path);
                }
                string expected = "TextureCodec/Payloads/" + AssetDatabase.AssetPathToGUID(item.path);
                if (item.guid != candidate.guid || item.guid != AssetDatabase.AssetPathToGUID(item.path) ||
                    item.payload != expected || item.width != candidate.width || item.height != candidate.height ||
                    Sha256(item.path) != item.sha256 || !File.Exists("Assets/Resources/" + item.payload + ".bytes") ||
                    !selectedPaths.Add(item.path))
                {
                    throw new InvalidOperationException("Invalid or stale texture selection: " + item.path);
                }
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(item.path);
                var importer = AssetImporter.GetAtPath(item.path) as TextureImporter;
                if (texture == null || texture.width != item.width || texture.height != item.height || importer == null ||
                    !importer.sRGBTexture || importer.textureShape != TextureImporterShape.Texture2D ||
                    importer.alphaSource != TextureImporterAlphaSource.FromInput ||
                    importer.isReadable != candidate.readable || (texture.mipmapCount > 1) != candidate.mipmaps ||
                    (importer.textureType != TextureImporterType.Default && importer.textureType != TextureImporterType.Sprite) ||
                    (importer.textureType == TextureImporterType.Sprite && !SpriteImportIsSafe(importer, item.path)))
                {
                    throw new InvalidOperationException("Texture import settings or dimensions changed: " + item.path);
                }
                ValidatePayload("Assets/Resources/" + item.payload + ".bytes");
            }
            foreach (var item in selected)
            {
                var candidate = candidates[item.path];
                var importer = (TextureImporter)AssetImporter.GetAtPath(item.path);
                if (!backups.ContainsKey(item.guid))
                {
                    backups.Add(item.guid, new ImportBackup
                    {
                        path = item.path,
                        guid = item.guid,
                        android = importer.GetPlatformTextureSettings("Android")
                    });
                }
                int index = entries.Count;
                entries.Add(new CompressedTextureRegistry.Entry
                {
                    width = item.width,
                    height = item.height,
                    mipmaps = candidate.mipmaps,
                    keepReadable = candidate.readable,
                    payload = item.payload,
                    payloadSha256 = Sha256("Assets/Resources/" + item.payload + ".bytes"),
                    sourcePath = item.path,
                    sourceSha256 = item.sha256
                });
                foreach (string group in candidate.levels.Where(group => !ExcludedLevel(settings, group)))
                {
                    if (!levels.TryGetValue(group, out var ids))
                    {
                        ids = new List<int>();
                        levels.Add(group, ids);
                    }
                    ids.Add(index);
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(BackupPath));
            File.WriteAllText(BackupPath, JsonUtility.ToJson(new BackupList { items = backups.Values.ToArray() }, true));
            // Persist recovery information before touching Android importer settings.
            AssetDatabase.Refresh();
            var registry = AssetDatabase.LoadAssetAtPath<CompressedTextureRegistry>(RegistryPath);
            if (registry == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RegistryPath));
                registry = ScriptableObject.CreateInstance<CompressedTextureRegistry>();
                AssetDatabase.CreateAsset(registry, RegistryPath);
            }
            registry.entries = entries.ToArray();
            Directory.CreateDirectory(GroupsDir);
            var registryLevels = new List<CompressedTextureRegistry.Level>();
            var groupAssets = new HashSet<string>();
            foreach (var pair in levels)
            {
                string groupName;
                using (var sha = SHA256.Create())
                {
                    groupName = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(pair.Key))).Replace("-", "").ToLowerInvariant();
                }
                string assetPath = GroupsDir + "/" + groupName + ".asset";
                var refs = AssetDatabase.LoadAssetAtPath<CompressedTextureLevelRefs>(assetPath);
                if (refs == null)
                {
                    refs = ScriptableObject.CreateInstance<CompressedTextureLevelRefs>();
                    AssetDatabase.CreateAsset(refs, assetPath);
                }
                refs.textures = pair.Value.Select(id => AssetDatabase.LoadAssetAtPath<Texture2D>(entries[id].sourcePath)).ToArray();
                EditorUtility.SetDirty(refs);
                groupAssets.Add(assetPath);
                registryLevels.Add(new CompressedTextureRegistry.Level
                {
                    prefabResourcePath = pair.Key,
                    entries = pair.Value.ToArray(),
                    refsPath = "TextureCodec/Groups/" + groupName
                });
            }
            registry.levels = registryLevels.ToArray();
            foreach (string path in Directory.GetFiles(GroupsDir, "*.asset"))
            {
                if (!groupAssets.Contains(path.Replace('\\', '/')))
                {
                    AssetDatabase.DeleteAsset(path.Replace('\\', '/'));
                }
            }
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            File.WriteAllLines(ListPath, selectedPaths.OrderBy(path => path, StringComparer.Ordinal));
            AssetDatabase.ImportAsset(ListPath, ImportAssetOptions.ForceUpdate);
            TextureCodecImportHook.Reset();
            foreach (var backup in backups.Values.Where(backup => !selected.Any(item => item.guid == backup.guid)))
            {
                RestoreImporter(backup);
            }
            foreach (var item in selected)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(item.path);
                var android = importer.GetPlatformTextureSettings("Android");
                if (!android.overridden)
                {
                    android.maxTextureSize = importer.maxTextureSize;
                }
                android.overridden = true;
                android.format = TextureImporterFormat.RGBA32;
                importer.SetPlatformTextureSettings(android);
                importer.SaveAndReimport();
            }
            var keep = new HashSet<string>(selected.Select(item => item.guid + ".bytes"));
            if (Directory.Exists(PayloadDir))
            {
                foreach (string path in Directory.GetFiles(PayloadDir, "*.bytes"))
                {
                    if (!keep.Contains(Path.GetFileName(path)))
                    {
                        AssetDatabase.DeleteAsset(path.Replace('\\', '/'));
                    }
                }
            }
            Debug.Log("TextureCodec: applied " + entries.Count + " textures. Call Prepare for startup and each decode group before displaying them.");
        }
        #endregion

        #region Original Import Recovery
        [MenuItem("Tools/Texture Codec/Restore Originals")]
        public static void Restore()
        {
            var backups = LoadBackups();
            if (File.Exists(ListPath) && File.ReadAllLines(ListPath).Any(line => !string.IsNullOrWhiteSpace(line)) && backups.Length == 0)
            {
                throw new InvalidOperationException("Importer backups are missing. Restore them from version control before clearing codec data.");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ListPath));
            File.WriteAllText(ListPath, string.Empty);
            AssetDatabase.ImportAsset(ListPath, ImportAssetOptions.ForceUpdate);
            TextureCodecImportHook.Reset();
            foreach (var backup in backups)
            {
                RestoreImporter(backup);
            }
            AssetDatabase.DeleteAsset(RegistryPath);
            if (Directory.Exists(GroupsDir))
            {
                AssetDatabase.DeleteAsset(GroupsDir);
            }
            if (Directory.Exists(PayloadDir))
            {
                AssetDatabase.DeleteAsset(PayloadDir);
            }
            AssetDatabase.DeleteAsset(BackupPath);
            AssetDatabase.SaveAssets();
            Debug.Log("TextureCodec: originals restored and generated payloads removed. The package can now be removed safely.");
        }
        private static ImportBackup[] LoadBackups()
        {
            return File.Exists(BackupPath)
                ? JsonUtility.FromJson<BackupList>(File.ReadAllText(BackupPath)).items
                : Array.Empty<ImportBackup>();
        }
        private static void RestoreImporter(ImportBackup backup)
        {
            string path = AssetDatabase.GUIDToAssetPath(backup.guid);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("Cannot restore texture importer: " + backup.path);
            }
            importer.SetPlatformTextureSettings(backup.android);
            importer.SaveAndReimport();
        }
        #endregion

        #region Integrity
        internal static void ValidatePayload(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 48 || reader.ReadUInt32() != 0x31435441)
                {
                    throw new InvalidDataException("Invalid ATC1 texture payload: " + path);
                }
                int rgbLength = reader.ReadInt32();
                if (rgbLength < 32 || rgbLength >= stream.Length - 8 || reader.ReadUInt32() != 0x46494B44)
                {
                    throw new InvalidDataException("Invalid IVF section in texture payload: " + path);
                }
            }
        }
        internal static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
            }
        }
        #endregion
    }
}
