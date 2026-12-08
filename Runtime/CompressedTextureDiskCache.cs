using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
namespace Gamistan.TextureCodec
{
    // Decoded pixels stored on the device so a level played before skips the AV1 decoder.
    // File: <key>.rgba = magic, width, height, length, SHA256(pixels) (48-byte header) + exact decoder output.
    // Key = payload SHA256 + size + format version, so changed art never reuses old pixels.
    // Any bad/missing file is just a cache miss (decode again). Storage is kept small on purpose:
    // only the LAST PLAYED level is kept, and only if its decoded size fits CapBytes; everything else is deleted.
    // Derived data only: never touches save/progress data.
    public static class CompressedTextureDiskCache
    {
        #region Built-in Method
        #endregion

        #region Location
        private const uint Magic = 0x41544331; // "ATC1"
        private const string Version = "rgba-v1";
        private const int HeaderSize = 48;
        private static string root;
        public static long CapBytes => 64L * 1024 * 1024;
        public static string Root
        {
            get
            {
                if (root == null)
                {
#if UNITY_EDITOR
                    root = Path.Combine(Application.persistentDataPath, "TextureCodecCache-v1-Editor");
#else
                    root = Path.Combine(Application.persistentDataPath, "TextureCodecCache-v1");
#endif
                }
                return root;
            }
        }
        public static string PathFor(CompressedTextureRegistry.Entry e)
        {
            string hash = e.payloadSha256.Substring(0, Math.Min(32, e.payloadSha256.Length));
            return Path.Combine(Root, hash + "-" + e.width + "x" + e.height + "-" + Version + ".rgba");
        }
        #endregion

        #region Read and Write
        private static readonly object writeLock = new object();
        private static System.Collections.Generic.HashSet<string> allowedPaths;
        // Worker thread. Returns null on any miss or mismatch.
        public static byte[] TryRead(string path, int width, int height)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                byte[] data = File.ReadAllBytes(path);
                int length = checked(width * height * 4);
                if (data.Length != HeaderSize + length)
                {
                    return null;
                }
                if (BitConverter.ToUInt32(data, 0) != Magic || BitConverter.ToInt32(data, 4) != width || BitConverter.ToInt32(data, 8) != height || BitConverter.ToInt32(data, 12) != length)
                {
                    return null;
                }
                byte[] hash;
                using (var sha = SHA256.Create())
                {
                    hash = sha.ComputeHash(data, HeaderSize, length);
                }
                for (int i = 0; i < 32; i++)
                {
                    if (hash[i] != data[16 + i])
                    {
                        return null;
                    }
                }
                var pixels = new byte[length];
                Buffer.BlockCopy(data, HeaderSize, pixels, 0, length);
                try
                {
                    File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                }
                catch
                {
                } // recently used
                return pixels;
            }
            catch
            {
                return null;
            }
        }
        // Worker thread. Failure is harmless: the next launch decodes again.
        public static void Write(string path, int width, int height, byte[] pixels)
        {
            try
            {
                lock (writeLock)
                {
                    if (allowedPaths != null && !allowedPaths.Contains(Path.GetFullPath(path)))
                    {
                        return;
                    }
                    if (pixels == null || pixels.Length != checked(width * height * 4))
                    {
                        return;
                    }
                    Directory.CreateDirectory(Root);
                    byte[] hash;
                    using (var sha = SHA256.Create())
                    {
                        hash = sha.ComputeHash(pixels);
                    }
                    string tmp = path + ".tmp";
                    using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    {
                        f.Write(BitConverter.GetBytes(Magic), 0, 4);
                        f.Write(BitConverter.GetBytes(width), 0, 4);
                        f.Write(BitConverter.GetBytes(height), 0, 4);
                        f.Write(BitConverter.GetBytes(pixels.Length), 0, 4);
                        f.Write(hash, 0, 32);
                        f.Write(pixels, 0, pixels.Length);
                    }
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    File.Move(tmp, path);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("TextureCodec cache write skipped: " + e.Message);
            }
        }
        #endregion

        #region Cleanup
        // Worker thread. Deletes every cached file except the given level's (pass an empty set to keep nothing).
        public static void KeepOnly(System.Collections.Generic.HashSet<string> keep)
        {
            try
            {
                lock (writeLock)
                {
                    allowedPaths = new System.Collections.Generic.HashSet<string>(keep);
                    if (!Directory.Exists(Root))
                    {
                        return;
                    }
                    foreach (var f in new DirectoryInfo(Root).GetFiles())
                    {
                        if (!keep.Contains(f.FullName))
                        {
                            try
                            {
                                f.Delete();
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }
        public static void ClearForQA()
        {
            try
            {
                lock (writeLock)
                {
                    allowedPaths = null;
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, true);
                    }
                }
            }
            catch
            {
            }
        }
        #endregion
    }
}
