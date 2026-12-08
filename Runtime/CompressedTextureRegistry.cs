using System;
using UnityEngine;
using UnityEngine.Serialization;
namespace Gamistan.TextureCodec
{
    public sealed class CompressedTextureRegistry : ScriptableObject
    {
        #region Built-in Method
        #endregion

        #region Registry Data
        [SerializeField] [FormerlySerializedAs("entries")] private Entry[] registryEntries = Array.Empty<Entry>();
        [SerializeField] [FormerlySerializedAs("levels")] private Level[] registryLevels = Array.Empty<Level>();
        public static string ResourcePath => "TextureCodec/Registry";
        public Entry[] entries
        {
            get => registryEntries;
            set => registryEntries = value ?? Array.Empty<Entry>();
        }
        public Level[] levels
        {
            get => registryLevels;
            set => registryLevels = value ?? Array.Empty<Level>();
        }
        public Level LevelFor(string prefabResourcePath)
        {
            foreach (Level level in registryLevels)
            {
                if (level != null && level.prefabResourcePath == prefabResourcePath)
                {
                    return level;
                }
            }
            return null;
        }
        public int[] EntriesFor(string prefabResourcePath)
        {
            if (string.IsNullOrEmpty(prefabResourcePath))
            {
                return Array.Empty<int>();
            }
            foreach (Level level in registryLevels)
            {
                if (level != null && level.prefabResourcePath == prefabResourcePath)
                {
                    return level.entries ?? Array.Empty<int>();
                }
            }
            return Array.Empty<int>();
        }
        #endregion

        #region Serialized Types
        [Serializable]
        public sealed class Entry
        {
            #region Built-in Method
            #endregion

            #region Texture Data
            [SerializeField] [FormerlySerializedAs("width")] private int storedWidth;
            [SerializeField] [FormerlySerializedAs("height")] private int storedHeight;
            [SerializeField] [FormerlySerializedAs("mipmaps")] private bool storedMipmaps;
            [SerializeField] [FormerlySerializedAs("keepReadable")] private bool storedKeepReadable;
            [SerializeField] [FormerlySerializedAs("payload")] private string storedPayload;
            [SerializeField] [FormerlySerializedAs("payloadSha256")] private string storedPayloadSha256;
            [SerializeField] [FormerlySerializedAs("sourcePath")] private string storedSourcePath;
            [SerializeField] [FormerlySerializedAs("sourceSha256")] private string storedSourceSha256;
            public int width
            {
                get => storedWidth;
                set => storedWidth = value;
            }
            public int height
            {
                get => storedHeight;
                set => storedHeight = value;
            }
            public bool mipmaps
            {
                get => storedMipmaps;
                set => storedMipmaps = value;
            }
            public bool keepReadable
            {
                get => storedKeepReadable;
                set => storedKeepReadable = value;
            }
            public string payload
            {
                get => storedPayload;
                set => storedPayload = value;
            }
            public string payloadSha256
            {
                get => storedPayloadSha256;
                set => storedPayloadSha256 = value;
            }
            public string sourcePath
            {
                get => storedSourcePath;
                set => storedSourcePath = value;
            }
            public string sourceSha256
            {
                get => storedSourceSha256;
                set => storedSourceSha256 = value;
            }
            #endregion
        }
        [Serializable]
        public sealed class Level
        {
            #region Built-in Method
            #endregion

            #region Group Data
            [SerializeField] [FormerlySerializedAs("prefabResourcePath")] private string resourcePath;
            [SerializeField] [FormerlySerializedAs("entries")] private int[] entryIds = Array.Empty<int>();
            [SerializeField] private string groupRefsPath;
            public string refsPath
            {
                get => groupRefsPath;
                set => groupRefsPath = value;
            }
            public string prefabResourcePath
            {
                get => resourcePath;
                set => resourcePath = value;
            }
            public int[] entries
            {
                get => entryIds;
                set => entryIds = value ?? Array.Empty<int>();
            }
            #endregion
        }
        #endregion
    }
}
