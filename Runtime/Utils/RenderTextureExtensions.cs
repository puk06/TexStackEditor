#nullable enable
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace net.puk06.TexStackEditor.Utils
{
    internal static class RenderTextureExtensions
    {
        internal static RenderTexture? CreateRenderTexture(int width, int height, RenderTextureReadWrite readWrite = RenderTextureReadWrite.Linear)
        {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, readWrite)
            {
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            if (!texture.Create())
            {
                LogUtils.LogError("Failed to create RenderTexture.");
                texture.DisposeRenderTexture();
                return null;
            }

            return texture;
        }

        internal static Texture2D ToTexture2D(this RenderTexture source)
        {
            var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, false);
            try
            {
                texture.ApplyStreamingMipmaps();

                ProcessTemporary(source.width, source.height, RenderTextureReadWrite.sRGB, (renderTexture) =>
                {
                    source.CopyTo(renderTexture);

                    texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                    texture.Apply();
                });

                return texture;
            }
            catch
            {
                Object.DestroyImmediate(texture);
                throw;
            }
        }

        internal static void ProcessTemporary(int width, int height, RenderTextureReadWrite readWrite, Action<RenderTexture> action)
        {
            var temporaryRenderTexture = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, readWrite);
            try
            {
                temporaryRenderTexture.filterMode = FilterMode.Bilinear;
                temporaryRenderTexture.wrapMode = TextureWrapMode.Clamp;

                var previousActiveRenderTexture = RenderTexture.active;
                RenderTexture.active = temporaryRenderTexture;
                try
                {
                    action(temporaryRenderTexture);
                }
                finally
                {
                    RenderTexture.active = previousActiveRenderTexture;
                }
            }
            finally
            {
                RenderTexture.ReleaseTemporary(temporaryRenderTexture);
            }
        }

        internal static void CopyTo(this Texture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination);
        }

        internal static void DisposeRenderTexture(this RenderTexture? renderTexture)
        {
            if (renderTexture == null) return;

            if (RenderTexture.active == renderTexture) RenderTexture.active = null;

            renderTexture.DiscardContents();
            renderTexture.Release();

            if (Application.isPlaying)
                Object.Destroy(renderTexture);
            else
                Object.DestroyImmediate(renderTexture);
        }
    }
}
