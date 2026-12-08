using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
namespace Gamistan.TextureCodec
{
    // Fills a level's AV1-shipped textures before the level is instantiated, cheapest source first:
    //  1. already filled and still in memory (current/last level is retained across UnloadUnusedAssets),
    //  2. device disk cache of decoded pixels for the last played level only, <= 64 MB (worker read + checksum),
    //  3. AV1 decode on a worker (then written to the disk cache).
    // GPU upload happens on the main thread, one texture per frame.
    // Payload layout: "ATC1", int32 rgbLength, IVF (AV1 4:4:4, planes are R,G,B), raw-DEFLATE alpha (even-sized canvas).
    public static class CompressedTextureLoader
    {
        #region Built-in Method
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void HookLowMemory()
        {
            registry = null;
            busy = false;
            StartupReady = false;
            startupRetained.Clear();
            retained.Clear();
            prepared = new ConditionalWeakTable<Texture2D, Marker>();
            Application.lowMemory -= ReleaseRetained;
            Application.lowMemory += ReleaseRetained;
        }
        #endregion

        #region Native Interop
        [DllImport("SatiswashArt", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sw_art_open(byte[] data, int length);
        [DllImport("SatiswashArt", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sw_art_next(
            IntPtr decoder,
            byte[] alpha,
            int alphaSize,
            int canvasWidth,
            int canvasHeight,
            int width,
            int height,
            out IntPtr rgba);
        [DllImport("SatiswashArt", CallingConvention = CallingConvention.Cdecl)]
        private static extern void sw_art_close(IntPtr decoder);
        #endregion

        #region Loading
        // Menu/UI textures decoded during the splash; kept for the whole session.
        private static readonly List<Texture2D> startupRetained = new List<Texture2D>();
        private static CompressedTextureRegistry registry;
        private static bool busy;
        public static string StartupGroup => "__startup";
        public static bool StartupReady
        {
            get;
            private set;
        }
        public static int LastCacheHits
        {
            get;
            private set;
        }
        public static int LastDecodes
        {
            get;
            private set;
        }
        public static int LastReused
        {
            get;
            private set;
        }
        public static bool Enabled
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#elif UNITY_EDITOR_OSX && UNITY_ANDROID
                // Android-target editor: textures are imported blank, so fill them here too.
                return true;
#else
                return false;
#endif
            }
        }
        public static IEnumerator Prepare(string prefabResourcePath, Func<bool> cancelled = null)
        {
            if (prefabResourcePath == StartupGroup && !Enabled)
            {
                StartupReady = true;
                yield break;
            }
            if (!Enabled)
            {
                yield break;
            }
            if (registry == null)
            {
                registry = Resources.Load<CompressedTextureRegistry>(CompressedTextureRegistry.ResourcePath);
            }
            int[] ids = registry != null ? registry.EntriesFor(prefabResourcePath) : Array.Empty<int>();
            foreach (int id in ids)
            {
                if (id < 0 || id >= registry.entries.Length || registry.entries[id] == null)
                {
                    throw new InvalidOperationException("TextureCodec registry contains an invalid texture index. Re-apply the selection.");
                }
            }
            if (prefabResourcePath == StartupGroup && ids.Length == 0)
            {
                StartupReady = true;
                yield break;
            }
            if (registry == null)
            {
                yield break;
            }
            while (busy)
            {
                if (cancelled != null && cancelled())
                {
                    yield break;
                }
                yield return null;
            }
            busy = true;
            LastCacheHits = LastDecodes = LastReused = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var filled = new List<Texture2D>();
            // Disk cache only for this level, and only if it is small enough; other levels' files are removed.
            long levelBytes = 0;
            foreach (int id in ids)
            {
                levelBytes += (long)registry.entries[id].width * registry.entries[id].height * 4 + 48;
            }
            bool startup = prefabResourcePath == StartupGroup;
            bool useCache = !startup && levelBytes <= CompressedTextureDiskCache.CapBytes; // the cache is for the last level only
            string cacheRoot = CompressedTextureDiskCache.Root;
            var keep = new HashSet<string>();
            if (useCache)
            {
                foreach (int id in ids)
                {
                    if (!string.IsNullOrEmpty(registry.entries[id].payloadSha256))
                    {
                        keep.Add(Path.GetFullPath(CompressedTextureDiskCache.PathFor(registry.entries[id])));
                    }
                }
            }
            if (ids.Length > 0 && !startup)
            {
                CompressedTextureDiskCache.KeepOnly(keep);
            }
            try
            {
                // Decode several textures at once on worker threads (one decoder per texture); upload on the main
                // thread as each finishes, one per frame. Measured on a phone: sequential decoding took 1.3–2 s per level.
                var pending = new Queue<(CompressedTextureRegistry.Entry e, Texture2D t)>();
                CompressedTextureRegistry.Level group = registry.LevelFor(prefabResourcePath);
                CompressedTextureLevelRefs refs = group != null && !string.IsNullOrEmpty(group.refsPath)
                    ? Resources.Load<CompressedTextureLevelRefs>(group.refsPath)
                    : null;
                if (ids.Length > 0 && (refs == null || refs.textures.Length != ids.Length))
                {
                    throw new InvalidOperationException("TextureCodec group references are missing or stale: " + prefabResourcePath);
                }
                for (int i = 0; i < ids.Length; i++)
                {
                    var e = registry.entries[ids[i]];
                    Texture2D t = refs.textures[i];
                    if (t == null)
                    {
                        throw new InvalidOperationException("TextureCodec cannot load texture " + e.sourcePath);
                    }
                    if (prepared.TryGetValue(t, out _))
                    {
                        filled.Add(t);
                        LastReused++;
                        continue;
                    }
                    pending.Enqueue((e, t));
                }
                int parallel = Mathf.Clamp(SystemInfo.processorCount / 2, 1, 4);
                var running = new List<(Job job, Texture2D t, Task<bool> task, bool retried)>();
                while (pending.Count > 0 || running.Count > 0)
                {
                    if (cancelled != null && cancelled())
                    {
                        yield break; // running workers finish on their own; they own no shared state
                    }
                    while (running.Count < parallel && pending.Count > 0)
                    {
                        var(e, t) = pending.Dequeue();
                        var job = new Job(e, useCache);
                        running.Add((job, t, Task.Run(job.Run), false));
                    }
                    int done = running.FindIndex(r => r.task.IsCompleted);
                    if (done < 0)
                    {
                        yield return null;
                        continue;
                    }
                    var r0 = running[done];
                    running.RemoveAt(done);
                    var job0 = r0.job;
                    var e0 = job0.Entry;
                    if (!r0.task.Result && job0.needsPayload && !r0.retried)
                    {
                        // Cache file was bad: load the AV1 payload (main thread) and decode instead.
                        job0.LoadPayload();
                        running.Add((job0, r0.t, Task.Run(job0.Run), true));
                        continue;
                    }
                    if (!r0.task.Result)
                    {
                        throw new InvalidOperationException("TextureCodec: " + job0.error + " (" + e0.sourcePath + ")");
                    }
                    var toCache = job0.PixelsToCache();
                    try
                    {
                        job0.Upload(r0.t);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("TextureCodec: upload failed for " + e0.sourcePath, ex);
                    }
                    prepared.Add(r0.t, new Marker());
                    filled.Add(r0.t);
                    if (job0.fromCache)
                    {
                        LastCacheHits++;
                    }
                    else
                    {
                        LastDecodes++;
                    }
                    if (toCache != null)
                    {
                        var c = toCache;
                        Task.Run(() => CompressedTextureDiskCache.Write(c.Value.path, c.Value.w, c.Value.h, c.Value.pixels));
                    }
                    yield return null;
                }
                if (startup)
                {
                    startupRetained.Clear();
                    startupRetained.AddRange(filled);
                    StartupReady = true;
                }
                else
                {
                    // Keep only this level's textures across Resources.UnloadUnusedAssets.
                    retained.Clear();
                    retained.AddRange(filled);
                }
            }
            finally
            {
                busy = false;
            }
            if (ids.Length > 0)
            {
                Debug.Log($"TextureCodec: {prefabResourcePath}: {LastReused} in memory, {LastCacheHits} from disk cache, {LastDecodes} decoded, {clock.ElapsedMilliseconds} ms");
            }
        }
        #endregion

        #region Memory Retention
        // Weak: when Unity unloads a texture, the reloaded object is new and must be filled again.
        private static ConditionalWeakTable<Texture2D, Marker> prepared = new ConditionalWeakTable<Texture2D, Marker>();
        // Strong references to the most recent level's filled textures so replay/re-entry doesn't decode again.
        private static readonly List<Texture2D> retained = new List<Texture2D>();
        // Low-memory: drop the retained level (it will reload from the disk cache next time).
        public static void ReleaseRetained()
        {
            retained.Clear();
        }
        // QA only: forget which textures are filled so the next Prepare goes through cache/decoder again.
        public static void ResetForQA()
        {
            retained.Clear();
            startupRetained.Clear();
            StartupReady = false;
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                prepared.Remove(t);
            }
        }
        #endregion

        #region Decode Job
        private sealed class Marker
        {
        }
        private sealed class Job
        {
            #region Built-in Method
            #endregion

            #region Decoding
            private readonly CompressedTextureRegistry.Entry e;
            private readonly string cachePath;
            private byte[] payload;
            private byte[] rgba;
            internal CompressedTextureRegistry.Entry Entry => e;
            internal bool fromCache { get; private set; }
            internal bool needsPayload { get; private set; }
            internal string error { get; private set; }
            internal Job(CompressedTextureRegistry.Entry entry, bool useCache)
            {
                e = entry;
                cachePath = !useCache || string.IsNullOrEmpty(entry.payloadSha256) ? null : CompressedTextureDiskCache.PathFor(entry);
                // Load the payload only if the cache can't serve it (checked on the worker); keep main-thread work small.
                if (cachePath == null || !File.Exists(cachePath))
                {
                    LoadPayload();
                }
            }
            internal void LoadPayload()
            {
                needsPayload = false;
                var asset = Resources.Load<TextAsset>(e.payload);
                payload = asset ? asset.bytes : null;
                if (asset)
                {
                    Resources.UnloadAsset(asset);
                }
            }
            internal bool Run()
            {
                if (cachePath != null && payload == null)
                {
                    rgba = CompressedTextureDiskCache.TryRead(cachePath, e.width, e.height);
                    if (rgba != null)
                    {
                        fromCache = true;
                        return true;
                    }
                    needsPayload = true;
                    error = "cache file invalid";
                    return false; // caller loads payload and retries
                }
                if (!Decode())
                {
                    return false;
                }
                return true; // cache is written after the upload, so the first load never waits on disk
            }
            private bool Decode()
            {
                IntPtr dec = IntPtr.Zero;
                try
                {
                    if (payload == null || payload.Length < 8 || payload[0] != 'A' || payload[1] != 'T' || payload[2] != 'C' || payload[3] != '1')
                    {
                        error = "missing or bad payload";
                        return false;
                    }
                    int rgbLen = BitConverter.ToInt32(payload, 4);
                    if (rgbLen <= 0 || rgbLen > payload.Length - 8)
                    {
                        error = "bad rgb length";
                        return false;
                    }
                    int cw = checked((e.width + 1) / 2 * 2);
                    int ch = checked((e.height + 1) / 2 * 2);
                    int count = checked(cw * ch);
                    var alpha = new byte[count];
                    using (var z = new DeflateStream(new MemoryStream(payload, 8 + rgbLen, payload.Length - 8 - rgbLen, false), CompressionMode.Decompress))
                    {
                        int read = 0;
                        while (read < count)
                        {
                            int n = z.Read(alpha, read, count - read);
                            if (n == 0)
                            {
                                error = "truncated alpha";
                                return false;
                            }
                            read += n;
                        }
                    }
                    var rgb = new byte[rgbLen];
                    Buffer.BlockCopy(payload, 8, rgb, 0, rgbLen);
                    dec = sw_art_open(rgb, rgbLen);
                    if (dec == IntPtr.Zero)
                    {
                        error = "decoder rejected stream";
                        return false;
                    }
                    int bytes = sw_art_next(dec, alpha, count, cw, ch, e.width, e.height, out IntPtr pixels);
                    if (bytes != e.width * e.height * 4 || pixels == IntPtr.Zero)
                    {
                        error = "decode failed " + bytes;
                        return false;
                    }
                    rgba = new byte[bytes];
                    Marshal.Copy(pixels, rgba, 0, bytes);
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
                finally
                {
                    if (dec != IntPtr.Zero)
                    {
                        sw_art_close(dec);
                    }
                }
            }
            // Freshly decoded pixels that should go to the disk cache (null for cache hits or uncached levels).
            internal (string path, int w, int h, byte[] pixels)? PixelsToCache()
            {
                if (fromCache || cachePath == null || rgba == null)
                {
                    return null;
                }
                return (cachePath, e.width, e.height, rgba);
            }
            internal void Upload(Texture2D t)
            {
                // Same size as the blank import, so sprite rects, borders and UVs stay valid.
                if (t.isReadable)
                {
                    t.Reinitialize(e.width, e.height, TextureFormat.RGBA32, e.mipmaps);
                    t.SetPixelData(rgba, 0); // top level only; Apply builds the smaller mips
                    t.Apply(e.mipmaps, !e.keepReadable);
                }
                else
                {
                    // Non-readable textures (the normal case) cannot take pixels from script, so fill a temporary
                    // texture and copy it on the GPU; the target never needs Read/Write.
                    var tmp = new Texture2D(e.width, e.height, TextureFormat.RGBA32, e.mipmaps);
                    try
                    {
                        tmp.SetPixelData(rgba, 0);
                        tmp.Apply(e.mipmaps, true);
                        // The Android import is blank RGBA32 of this size and mip count, so formats match.
                        if (t.format != TextureFormat.RGBA32 || t.width != e.width || t.height != e.height || t.mipmapCount != tmp.mipmapCount)
                        {
                            throw new InvalidOperationException("import is " + t.format + " " + t.width + "x" + t.height + " mips " + t.mipmapCount + ", expected RGBA32 " + e.width + "x" + e.height + " mips " + tmp.mipmapCount);
                        }
                        Graphics.CopyTexture(tmp, t);
                    }
                    finally
                    {
                        if (Application.isPlaying)
                        {
                            UnityEngine.Object.Destroy(tmp);
                        }
                        else
                        {
                            UnityEngine.Object.DestroyImmediate(tmp);
                        }
                    }
                }
                rgba = null;
            }
            #endregion
        }
        #endregion
    }
}
