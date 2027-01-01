#nullable enable
using System.Collections.Generic;
using net.puk06.TexStackEditor.Editor.Extension;
using net.puk06.TexStackEditor.Editor.Services.Graphics;
using net.puk06.TexStackEditor.Interfaces;
using net.puk06.TexStackEditor.Models;
using net.puk06.TexStackEditor.Utils;
using UnityEngine;

namespace net.puk06.TexStackEditor.Editor.Services
{
    internal static class TextureBuilder
    {
        internal static RenderTexture? Build(TSELayerStack parent)
        {
            return TSEGraphicsBackendSelector.ExecuteWithFallback(context =>
            {
                var surface = BuildSurface(context, parent);
                if (surface == null) return null;

                try
                {
                    return context.Materialize(surface);
                }
                finally
                {
                    surface.Dispose();
                }
            });
        }

        internal static RenderTexture? BuildNode(TSELayerNode node)
        {
            return TSEGraphicsBackendSelector.ExecuteWithFallback(context =>
            {
                var surface = BuildNodeSurface(context, node);
                if (surface == null) return null;

                try
                {
                    return context.Materialize(surface);
                }
                finally
                {
                    surface.Dispose();
                }
            });
        }

        private static ITSEGraphicsSurface? BuildSurface(ITSEGraphicsContext context, TSELayerStack parent)
        {
            if (!parent.IsActiveTSEComponent()) return null;
            ITSEGraphicsSurface? result = null;

            try
            {
                foreach (var node in GetNodes(parent.transform))
                {
                    var layerTexture = BuildNodeSurface(context, node);
                    if (layerTexture == null) continue;

                    try
                    {
                        if (result == null)
                        {
                            result = context.CreateRenderTexture(layerTexture.Width, layerTexture.Height);
                            if (result == null) return null;
                        }

                        var blendedTexture = context.Blend(result, layerTexture, node.LayerNodeConfiguration);
                        if (blendedTexture == null)
                        {
                            result.Dispose();
                            result = null;
                            return null;
                        }

                        var previousResult = result;
                        result = blendedTexture;
                        previousResult.Dispose();
                    }
                    finally
                    {
                        layerTexture.Dispose();
                    }
                }

                var finalResult = result;
                result = null;
                return finalResult;
            }
            catch
            {
                result?.Dispose();
                throw;
            }
        }

        private static ITSEGraphicsSurface? BuildNodeSurface(ITSEGraphicsContext context, TSELayerNode node)
        {
            return node switch
            {
                TSELayerFolder folder => BuildFolderSurface(context, folder),
                TSETextureLayer layer => BuildTextureLayerSurface(context, layer),
                TSEExternalToolLayer externalLayer => BuildExternalLayerSurface(context, externalLayer),
                _ => null
            };
        }

        private static ITSEGraphicsSurface? BuildFolderSurface(ITSEGraphicsContext context, TSELayerFolder folder)
        {
            if (!folder.IsActiveTSEComponent()) return null;

            ITSEGraphicsSurface? layerProcessedTexture = null;

            try
            {
                foreach (var node in GetNodes(folder.transform))
                {
                    var layerTexture = BuildNodeSurface(context, node);
                    if (layerTexture == null) continue;

                    try
                    {
                        if (layerProcessedTexture == null)
                        {
                            layerProcessedTexture = context.CreateRenderTexture(layerTexture.Width, layerTexture.Height);
                            if (layerProcessedTexture == null) return null;
                        }

                        var blendedTexture = context.Blend(layerProcessedTexture, layerTexture, node.LayerNodeConfiguration);
                        if (blendedTexture == null)
                        {
                            layerProcessedTexture.Dispose();
                            layerProcessedTexture = null;
                            return null;
                        }

                        var previousTexture = layerProcessedTexture;
                        layerProcessedTexture = blendedTexture;
                        previousTexture.Dispose();
                    }
                    finally
                    {
                        layerTexture.Dispose();
                    }
                }

                var processedTexture = layerProcessedTexture;
                layerProcessedTexture = null;
                if (processedTexture == null) return null;

                try
                {
                    return context.Process(folder, processedTexture);
                }
                finally
                {
                    processedTexture.Dispose();
                }
            }
            catch
            {
                layerProcessedTexture?.Dispose();
                throw;
            }
        }

        private static ITSEGraphicsSurface? BuildTextureLayerSurface(ITSEGraphicsContext context, TSETextureLayer layer)
        {
            var layerTextureSource = layer.LayerTexture;
            if (!layer.IsActiveTSEComponent() || layerTextureSource == null) return null;

            var layerTexture = context.UploadTexture(layerTextureSource);
            if (layerTexture == null) return null;

            try
            {
                return context.Process(layer, layerTexture);
            }
            finally
            {
                layerTexture.Dispose();
            }
        }

        private static ITSEGraphicsSurface? BuildExternalLayerSurface(ITSEGraphicsContext context, TSEExternalToolLayer externalLayer)
        {
            if (!externalLayer.IsActiveTSEComponent()) return null;

            if (!externalLayer.TryGetComponent<ITSEExternalLayerProvider>(out var externalLayerProvider))
            {
                LogUtils.LogError($"External layer '{externalLayer.name}' does not have a component implementing ITSEExternalLayerProvider.");
                return null;
            }

            var size = externalLayerProvider.GetExternalLayerTextureSize();
            var targetTexture = RenderTextureExtensions.CreateRenderTexture(size.x, size.y);
            if (targetTexture == null) return null;

            try
            {
                externalLayerProvider.RenderExternalLayerTexture(targetTexture);

                var uploadedTexture = context.UploadTexture(targetTexture);
                if (uploadedTexture == null) return null;

                try
                {
                    return context.Process(externalLayer, uploadedTexture);
                }
                finally
                {
                    uploadedTexture.Dispose();
                }
            }
            finally
            {
                targetTexture.DisposeRenderTexture();
            }
        }

        private static IEnumerable<TSELayerNode> GetNodes(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                if (parent.GetChild(i).TryGetComponent<TSELayerNode>(out var node))
                    yield return node;
            }
        }
    }
}
