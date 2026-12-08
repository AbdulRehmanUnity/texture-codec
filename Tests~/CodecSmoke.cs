using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class CodecSmoke
{
    #region Built-in Method
    #endregion
    #region Setup
    private const string TexturePath = "Assets/Smoke/gradient.png";
    private static Type Pipeline => Type.GetType("Gamistan.TextureCodec.Editor.TextureCodecBuild, Gamistan.TextureCodec.Editor", true);
    public static void Setup()
    {
        Directory.CreateDirectory("Assets/Smoke");
        Directory.CreateDirectory("Assets/Nested/Resources/Smoke");
        Texture2D texture = new Texture2D(256, 256, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[256 * 256];
        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                pixels[y * 256 + x] = new Color32((byte)x, (byte)y, (byte)((x + y) / 2), (byte)(x < 16 ? 0 : 255));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        File.WriteAllBytes(TexturePath, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.Refresh();
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.isReadable = true;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        TextureImporterSettings spriteSettings = new TextureImporterSettings();
        importer.ReadTextureSettings(spriteSettings);
        spriteSettings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(spriteSettings);
        TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
        android.overridden = true;
        android.format = TextureImporterFormat.ASTC_6x6;
        android.maxTextureSize = 512;
        importer.SetPlatformTextureSettings(android);
        SerializedObject importerObject = new SerializedObject(importer);
        importerObject.FindProperty("m_SpriteGenerateFallbackPhysicsShape").boolValue = false;
        importerObject.ApplyModifiedPropertiesWithoutUndo();
        importer.SaveAndReimport();
        GameObject root = new GameObject("CodecSmoke");
        root.AddComponent<SpriteRenderer>().sprite = AssetDatabase.LoadAllAssetsAtPath(TexturePath).OfType<Sprite>().Single();
        PrefabUtility.SaveAsPrefabAsset(root, "Assets/Nested/Resources/Smoke/Level.prefab");
        UnityEngine.Object.DestroyImmediate(root);
        Type settingsType = Type.GetType("Gamistan.TextureCodec.Editor.TextureCodecSettings, Gamistan.TextureCodec.Editor", true);
        settingsType.GetMethod("Load", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        UnityEngine.Object settings = AssetDatabase.LoadMainAssetAtPath("Assets/TextureCodecData/TextureCodecSettings.asset");
        SerializedObject serialized = new SerializedObject(settings);
        SerializedProperty paths = serialized.FindProperty("levelPrefabResourcePaths");
        paths.arraySize = 1;
        paths.GetArrayElementAtIndex(0).stringValue = "Smoke/Level";
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Pipeline.GetMethod("Collect", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        string candidates = File.ReadAllText(".local/texture-codec/candidates.json");
        if (!candidates.Contains(TexturePath))
        {
            throw new Exception("Synthetic nested-Resources prefab texture missing from candidates");
        }
        Debug.Log("CODEC_SMOKE_SETUP_PASS: nested Resources prefab candidate collected.");
    }
    #endregion
    #region Runtime Verification
    public static void Verify()
    {
        Runtime();
        Cache();
        Integrity();
    }
    public static void Runtime()
    {
        Type loader = Type.GetType("Gamistan.TextureCodec.CompressedTextureLoader, Gamistan.TextureCodec", true);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        Type cache = Type.GetType("Gamistan.TextureCodec.CompressedTextureDiskCache, Gamistan.TextureCodec", true);
        FieldInfo root = cache.GetField("root", flags);
        root.SetValue(null, Path.GetFullPath(".local/texture-codec/runtime-cache"));
        cache.GetMethod("ClearForQA", flags).Invoke(null, null);
        loader.GetMethod("ResetForQA", flags).Invoke(null, null);
        Prepare(loader, flags);
        if ((int)loader.GetProperty("LastDecodes", flags).GetValue(null) != 1)
        {
            throw new Exception("Cold loader did not decode synthetic texture");
        }
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        Color32[] decoded = texture.GetPixels32();
        if (!decoded.Any(pixel => pixel.a != 0))
        {
            throw new Exception("Runtime upload left placeholder blank");
        }
        Prepare(loader, flags);
        if ((int)loader.GetProperty("LastReused", flags).GetValue(null) != 1)
        {
            throw new Exception("Loader memory replay missed");
        }
        System.Threading.Thread.Sleep(1000);
        loader.GetMethod("ResetForQA", flags).Invoke(null, null);
        Prepare(loader, flags);
        if ((int)loader.GetProperty("LastCacheHits", flags).GetValue(null) != 1 || !decoded.SequenceEqual(texture.GetPixels32()))
        {
            throw new Exception("Loader disk replay failed or pixels differ");
        }
        string cacheFile = Directory.GetFiles((string)root.GetValue(null), "*.rgba").Single();
        byte[] corrupt = File.ReadAllBytes(cacheFile);
        corrupt[corrupt.Length - 1] ^= 1;
        File.WriteAllBytes(cacheFile, corrupt);
        loader.GetMethod("ResetForQA", flags).Invoke(null, null);
        Prepare(loader, flags);
        if ((int)loader.GetProperty("LastDecodes", flags).GetValue(null) != 1 || !decoded.SequenceEqual(texture.GetPixels32()))
        {
            throw new Exception("Corrupt disk cache did not fall back to decoder");
        }
        Debug.Log("CODEC_SMOKE_RUNTIME_PASS: native decode, GPU upload, memory/disk replay, corrupt-cache decoder fallback with exact pixels.");
    }
    private static void Prepare(Type loader, BindingFlags flags)
    {
        var routine = (System.Collections.IEnumerator)loader.GetMethod("Prepare", flags).Invoke(null, new object[] { "Smoke/Level", null });
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (routine.MoveNext())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Texture preparation timed out");
            }
            System.Threading.Thread.Sleep(1);
        }
    }
    #endregion
    #region Cache Verification
    public static void Cache()
    {
        Type cache = Type.GetType("Gamistan.TextureCodec.CompressedTextureDiskCache, Gamistan.TextureCodec", true);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        FieldInfo root = cache.GetField("root", flags);
        string previousRoot = (string)root.GetValue(null);
        string isolatedRoot = Path.GetFullPath(".local/texture-codec/smoke-cache");
        root.SetValue(null, isolatedRoot);
        try
        {
            byte[] pixels = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
            string path = Path.Combine(isolatedRoot, "smoke.rgba");
            cache.GetMethod("KeepOnly", flags).Invoke(null, new object[] { new System.Collections.Generic.HashSet<string> { path } });
            cache.GetMethod("Write", flags).Invoke(null, new object[] { path, 4, 4, pixels });
            byte[] result = (byte[])cache.GetMethod("TryRead", flags).Invoke(null, new object[] { path, 4, 4 });
            if (result == null || !pixels.SequenceEqual(result))
            {
                throw new Exception("Disk cache round trip differs");
            }
            byte[] corrupt = File.ReadAllBytes(path);
            corrupt[corrupt.Length - 1] ^= 1;
            File.WriteAllBytes(path, corrupt);
            if (cache.GetMethod("TryRead", flags).Invoke(null, new object[] { path, 4, 4 }) != null)
            {
                throw new Exception("Corrupt cache accepted");
            }
            cache.GetMethod("KeepOnly", flags).Invoke(null, new object[] { new System.Collections.Generic.HashSet<string> { path } });
            cache.GetMethod("Write", flags).Invoke(null, new object[] { path, 4, 4, pixels });
            if (cache.GetMethod("TryRead", flags).Invoke(null, new object[] { path, 4, 4 }) == null)
            {
                throw new Exception("Corrupt cache repair failed");
            }
            Debug.Log("CODEC_SMOKE_CACHE_PASS: exact round trip, corrupt cache rejected, replacement readable.");
        }
        finally
        {
            root.SetValue(null, previousRoot);
        }
    }
    #endregion
    #region Build Integrity Verification
    public static void Integrity()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        Type registryType = Type.GetType("Gamistan.TextureCodec.CompressedTextureRegistry, Gamistan.TextureCodec", true);
        Type check = Type.GetType("Gamistan.TextureCodec.Editor.TextureCodecBuildCheck, Gamistan.TextureCodec.Editor", true);
        object registry = AssetDatabase.LoadMainAssetAtPath("Assets/Resources/TextureCodec/Registry.asset");
        Array entries = (Array)registryType.GetProperty("entries").GetValue(registry);
        object entry = entries.GetValue(0);
        MethodInfo validate = check.GetMethod("ValidateEntry", flags);
        var errors = new System.Collections.Generic.List<string>();
        validate.Invoke(null, new object[] { entry, errors });
        if (errors.Count != 0)
        {
            throw new Exception("Valid registry rejected: " + string.Join(";", errors));
        }
        string payloadPath = "Assets/Resources/" + entry.GetType().GetProperty("payload").GetValue(entry) + ".bytes";
        foreach (string path in new[] { payloadPath, TexturePath })
        {
            byte[] original = File.ReadAllBytes(path);
            try
            {
                byte[] changed = (byte[])original.Clone();
                changed[changed.Length - 1] ^= 1;
                File.WriteAllBytes(path, changed);
                errors.Clear();
                validate.Invoke(null, new object[] { entry, errors });
                if (!errors.Any(error => error.Contains("stale") || error.Contains("changed")))
                {
                    throw new Exception("Changed source/payload not rejected: " + path);
                }
            }
            finally
            {
                File.WriteAllBytes(path, original);
            }
        }
        Debug.Log("CODEC_SMOKE_INTEGRITY_PASS: valid registry accepted; changed payload and source rejected.");
    }
    public static void BuildAndroid()
    {
        PlayerSettings.companyName = "Gamistan";
        PlayerSettings.productName = "TextureCodecSmoke";
        PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.gamistan.texturecodecsmoke");
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, "Assets/Smoke/Smoke.unity");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Smoke/Smoke.unity" },
            locationPathName = ".local/texture-codec/smoke.apk",
            target = BuildTarget.Android,
            options = BuildOptions.DetailedBuildReport
        });
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
        {
            throw new Exception("Android smoke player build failed");
        }
        Debug.Log("CODEC_SMOKE_ANDROID_BUILD_PASS: " + report.summary.totalSize + " bytes");
    }
    public static void UnsupportedBuild()
    {
        bool gateLogged = false;
        Application.LogCallback callback = (message, stack, type) =>
        {
            if (message.Contains("TextureCodec supports Android builds only"))
            {
                gateLogged = true;
            }
        };
        Application.logMessageReceived += callback;
        try
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, "Assets/Smoke/Smoke.unity");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Smoke/Smoke.unity" },
                locationPathName = ".local/texture-codec/unsupported-ios",
                target = BuildTarget.iOS
            });
            if (!gateLogged || report.summary.result != UnityEditor.Build.Reporting.BuildResult.Failed)
            {
                throw new Exception("Unsupported build did not fail at codec gate");
            }
        }
        finally
        {
            Application.logMessageReceived -= callback;
        }
        Debug.Log("CODEC_SMOKE_UNSUPPORTED_BUILD_PASS: iOS build rejected before shipping unused payloads.");
    }
    #endregion
    #region Candidate Safety Verification
    public static void CandidateSafety()
    {
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
        TextureImporterSettings settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.Tight;
        importer.SetTextureSettings(settings);
        importer.SaveAndReimport();
        AssertExcluded("tight mesh");
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);
        SerializedObject serialized = new SerializedObject(importer);
        serialized.FindProperty("m_SpriteGenerateFallbackPhysicsShape").boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        importer.SaveAndReimport();
        AssertExcluded("generated physics shape");
        serialized = new SerializedObject(importer);
        serialized.FindProperty("m_SpriteGenerateFallbackPhysicsShape").boolValue = false;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        importer.SaveAndReimport();
        Pipeline.GetMethod("Collect").Invoke(null, null);
        if (!File.ReadAllText(".local/texture-codec/candidates.json").Contains(TexturePath))
        {
            throw new Exception("Safe full-rect sprite was excluded");
        }
        Debug.Log("CODEC_SMOKE_CANDIDATE_SAFETY_PASS: tight mesh and generated physics shapes excluded; safe sprite accepted.");
    }
    private static void AssertExcluded(string reason)
    {
        Pipeline.GetMethod("Collect").Invoke(null, null);
        if (File.ReadAllText(".local/texture-codec/candidates.json").Contains(TexturePath))
        {
            throw new Exception("Unsafe sprite accepted: " + reason);
        }
    }
    #endregion
    #region Apply And Restore
    public static void Apply()
    {
        Pipeline.GetMethod("Apply", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        if (texture.width != 256 || texture.height != 256 || texture.format != TextureFormat.RGBA32)
        {
            throw new Exception("Android placeholder dimensions or format differ");
        }
        if (texture.GetPixels32().Any(pixel => pixel.a != 0))
        {
            throw new Exception("Android placeholder contains nontransparent pixels");
        }
        Sprite sprite = AssetDatabase.LoadAllAssetsAtPath(TexturePath).OfType<Sprite>().Single();
        if (sprite.vertices.Length < 3)
        {
            throw new Exception("Sprite geometry missing");
        }
        Debug.Log("CODEC_SMOKE_APPLY_PASS: blank RGBA32 placeholder with preserved sprite geometry.");
    }
    public static void Restore()
    {
        Pipeline.GetMethod("Restore", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
        TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
        if (!android.overridden || android.format != TextureImporterFormat.ASTC_6x6 || android.maxTextureSize != 512)
        {
            throw new Exception("Restore did not recover original Android override");
        }
        if (!texture.GetPixels32().Any(pixel => pixel.a != 0))
        {
            throw new Exception("Restore left texture transparent");
        }
        Debug.Log("CODEC_SMOKE_RESTORE_PASS: original source pixels restored.");
    }
    #endregion
}
