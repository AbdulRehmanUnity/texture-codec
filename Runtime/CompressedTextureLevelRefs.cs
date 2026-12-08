using System;
using UnityEngine;

namespace Gamistan.TextureCodec
{
    // Exact texture references for one decode group, ordered like its registry entry IDs.
    public sealed class CompressedTextureLevelRefs : ScriptableObject
    {
        #region Built-in Method
        #endregion

        #region Group Textures
        [SerializeField] private Texture2D[] groupTextures = Array.Empty<Texture2D>();
        public Texture2D[] textures
        {
            get => groupTextures;
            set => groupTextures = value ?? Array.Empty<Texture2D>();
        }
        #endregion
    }
}
