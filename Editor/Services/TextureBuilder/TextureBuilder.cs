#nullable enable
using System.Collections.Generic;
using net.puk06.TexStackEditor.Editor.Extension;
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
            if (!parent.IsActiveTSEComponent()) return null;
            RenderTexture? result = null;

            try
            {
                foreach (var node in GetNodes(parent.transform))
                {
                    var layerTexture = BuildNode(node);
                    if (layerTexture == null) continue;

                    try
                    {
                        if (result == null)
                        {
                            result = RenderTextureExtensions.CreateRenderTexture(layerTexture.width, layerTexture.height);
                            if (result == null) return null;
                        }

                        var blendedTexture = Blend(result, layerTexture, node.LayerNodeConfiguration);
                        if (blendedTexture == null)
                        {
                            result.DisposeRenderTexture();
                            result = null;
                            return null;
                        }

                        var previousResult = result;
                        result = blendedTexture;
                        previousResult.DisposeRenderTexture();
                    }
                    finally
                    {
                        layerTexture.DisposeRenderTexture();
                    }
                }

                return result;
            }
            catch
            {
                if (result != null) result.DisposeRenderTexture();
                throw;
            }
        }

        internal static RenderTexture? BuildNode(TSELayerNode node)
        {
            return node switch
            {
                TSELayerFolder folder => Build(folder),
                TSETextureLayer layer => Build(layer),
                TSEExternalToolLayer externalLayer => Build(externalLayer),
                _ => null
            };
        }

        private static RenderTexture? Build(TSELayerFolder folder)
        {
            if (!folder.IsActiveTSEComponent()) return null;

            RenderTexture? layerProcessedTexture = null;

            try
            {
                foreach (var node in GetNodes(folder.transform))
                {
                    var layerTexture = BuildNode(node);
                    if (layerTexture == null) continue;

                    try
                    {
                        if (layerProcessedTexture == null)
                        {
                            layerProcessedTexture = RenderTextureExtensions.CreateRenderTexture(layerTexture.width, layerTexture.height);
                            if (layerProcessedTexture == null) return null;
                        }

                        var blendedTexture = Blend(layerProcessedTexture, layerTexture, node.LayerNodeConfiguration);
                        if (blendedTexture == null)
                        {
                            layerProcessedTexture.DisposeRenderTexture();
                            layerProcessedTexture = null;
                            return null;
                        }

                        var previousTexture = layerProcessedTexture;
                        layerProcessedTexture = blendedTexture;
                        previousTexture.DisposeRenderTexture();
                    }
                    finally
                    {
                        layerTexture.DisposeRenderTexture();
                    }
                }

                var processedTexture = layerProcessedTexture;
                layerProcessedTexture = null;
                if (processedTexture == null) return null;

                try
                {
                    return Process(folder, processedTexture);
                }
                finally
                {
                    processedTexture.DisposeRenderTexture();
                }
            }
            catch
            {
                if (layerProcessedTexture != null) layerProcessedTexture.DisposeRenderTexture();
                throw;
            }
        }

        private static RenderTexture? Build(TSETextureLayer layer)
        {
            var layerTextureSource = layer.LayerTexture;
            if (!layer.IsActiveTSEComponent() || layerTextureSource == null) return null;

            var layerTexture = RenderTextureExtensions.CreateRenderTexture(layerTextureSource.width, layerTextureSource.height);
            if (layerTexture == null) return null;

            try
            {
                layerTextureSource.CopyTo(layerTexture);
                return Process(layer, layerTexture);
            }
            finally
            {
                layerTexture.DisposeRenderTexture();
            }
        }

        private static RenderTexture? Build(TSEExternalToolLayer externalLayer)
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
                return Process(externalLayer, targetTexture);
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

        private static RenderTexture? Blend(RenderTexture baseTexture, RenderTexture layerTexture, LayerNodeConfiguration configuration)
        {
            var blenderShader = TSEShaderEngine.TextureBlenderComputeShader;
            if (blenderShader == null) TSEShaderEngine.LoadShaders();

            if (blenderShader == null)
            {
                LogUtils.LogError("Failed to load blender compute shader.");
                return null;
            }

            int kernel = blenderShader.FindKernel("CSMain");

            int canvasWidth = Mathf.Max(baseTexture.width, layerTexture.width);
            int canvasHeight = Mathf.Max(baseTexture.height, layerTexture.height);

            var baseScale = new Vector2((float)baseTexture.width / canvasWidth, (float)baseTexture.height / canvasHeight);
            var layerScale = new Vector2((float)layerTexture.width / canvasWidth, (float)layerTexture.height / canvasHeight);

            var targetTexture = RenderTextureExtensions.CreateRenderTexture(canvasWidth, canvasHeight);
            if (targetTexture == null) return null;

            try
            {
                blenderShader.SetTexture(kernel, "_BaseTex", baseTexture);
                blenderShader.SetTexture(kernel, "_LayerTex", layerTexture);
                blenderShader.SetTexture(kernel, "_TargetTex", targetTexture);

                blenderShader.SetInts("_CanvasSize", new int[] { canvasWidth, canvasHeight });

                blenderShader.SetVector("_BaseTexScale", baseScale);
                blenderShader.SetVector("_LayerTexScale", layerScale);

                blenderShader.SetFloat("_LayerOpacity", configuration.Opacity);
                blenderShader.SetInt("_LayerBlendMode", (int)configuration.BlendMode);

                blenderShader.SetVector("_LayerCompositePosition", new Vector2((float)configuration.CompositePosition.x / canvasWidth, (float)configuration.CompositePosition.y / canvasHeight));
                blenderShader.SetVector("_LayerCompositeScale", configuration.CompositeScale);
                blenderShader.SetFloat("_LayerCompositeRotation", configuration.CompositeRotation);

                int threadGroupX = Mathf.CeilToInt(canvasWidth / 16.0f);
                int threadGroupY = Mathf.CeilToInt(canvasHeight / 16.0f);
                blenderShader.Dispatch(kernel, threadGroupX, threadGroupY, 1);

                return targetTexture;
            }
            catch
            {
                targetTexture.DisposeRenderTexture();
                throw;
            }
        }
        private static RenderTexture? Process(TSELayerNode node, RenderTexture sourceTexture)
        {
            var processorShader = TSEShaderEngine.TextureProcessorComputeShader;
            if (processorShader == null) TSEShaderEngine.LoadShaders();

            if (processorShader == null)
            {
                LogUtils.LogError("Failed to load processor compute shader.");
                return null;
            }

            var targetTexture = RenderTextureExtensions.CreateRenderTexture(sourceTexture.width, sourceTexture.height);
            if (targetTexture == null) return null;

            static int convertColorValueToInt32(float colorValue) => Mathf.RoundToInt(colorValue * 255f);
            static int[] toInt32Array(Color color) => new int[4] { convertColorValueToInt32(color.r), convertColorValueToInt32(color.g), convertColorValueToInt32(color.b), convertColorValueToInt32(color.a) };

            Texture2D? v3GradientTexture = null;

            try
            {
                int kernel = processorShader.FindKernel("CSMain");

                processorShader.SetTexture(kernel, "_SourceTex", sourceTexture);
                processorShader.SetTexture(kernel, "_TargetTex", targetTexture);

                processorShader.SetBool("_UseMask", node.MaskConfiguration.IsEnabled && node.MaskConfiguration.MaskTexture != null);

                processorShader.SetTexture(kernel, "_MaskTex", (node.MaskConfiguration.IsEnabled && node.MaskConfiguration.MaskTexture != null) ? node.MaskConfiguration.MaskTexture : DummyRenderTexture.Instance);

                var maskScale = node.MaskConfiguration.MaskTexture == null ? new() : new Vector2((float)node.MaskConfiguration.MaskTexture.width / sourceTexture.width, (float)node.MaskConfiguration.MaskTexture.height / sourceTexture.height);
                processorShader.SetVector("_MaskTexScale", maskScale);
                processorShader.SetInt("_MaskSelectionType", (int)node.MaskConfiguration.MaskSelectionType);
                processorShader.SetBool("_IsBackgroundTransparent", node.MaskConfiguration.MaskBlendSettings.IsBackgroundTransparent);

                processorShader.SetBool("_ColorAdjustmentConfigurationEnabled", node.ColorAdjustmentConfiguration.IsEnabled);

                processorShader.SetInt("_ColorMode", (int)node.ColorAdjustmentConfiguration.Mode);

                processorShader.SetInts("_NormalSourceColor", toInt32Array(node.ColorAdjustmentConfiguration.NormalColorSettings.SourceColor));
                processorShader.SetInts("_NormalTargetColor", toInt32Array(node.ColorAdjustmentConfiguration.NormalColorSettings.TargetColor));

                processorShader.SetFloat("_V1Weight", node.ColorAdjustmentConfiguration.V1ColorSettings.Weight);
                processorShader.SetFloat("_V1Minimum", node.ColorAdjustmentConfiguration.V1ColorSettings.Minimum);

                processorShader.SetFloat("_V2Weight", node.ColorAdjustmentConfiguration.V2ColorSettings.Weight);
                processorShader.SetFloat("_V2Radius", node.ColorAdjustmentConfiguration.V2ColorSettings.Radius);
                processorShader.SetFloat("_V2Minimum", node.ColorAdjustmentConfiguration.V2ColorSettings.Minimum);
                processorShader.SetBool("_V2IncludeOutside", node.ColorAdjustmentConfiguration.V2ColorSettings.IncludeOutside);

                v3GradientTexture = node.ColorAdjustmentConfiguration.V3ColorSettings.Gradient.ToTexture(node.ColorAdjustmentConfiguration.V3ColorSettings.Resolution);
                processorShader.SetTexture(kernel, "_V3Gradient", v3GradientTexture);
                processorShader.SetInt("_V3GradientWidth", node.ColorAdjustmentConfiguration.V3ColorSettings.Resolution);

                processorShader.SetBool("_AdvancedColorConfigurationEnabled", node.AdvancedColorConfiguration.IsEnabled);
                processorShader.SetFloat("_Hue", node.AdvancedColorConfiguration.Hue / 360f);
                processorShader.SetFloat("_Saturation", node.AdvancedColorConfiguration.Saturation);
                processorShader.SetFloat("_Value", node.AdvancedColorConfiguration.Value);
                processorShader.SetFloat("_Brightness", node.AdvancedColorConfiguration.Brightness);
                processorShader.SetFloat("_Contrast", node.AdvancedColorConfiguration.Contrast);
                processorShader.SetFloat("_Gamma", node.AdvancedColorConfiguration.Gamma);
                processorShader.SetFloat("_Exposure", node.AdvancedColorConfiguration.Exposure);
                processorShader.SetFloat("_Transparency", node.AdvancedColorConfiguration.Transparency);

                int threadGroupX = Mathf.CeilToInt(sourceTexture.width / 16.0f);
                int threadGroupY = Mathf.CeilToInt(sourceTexture.height / 16.0f);
                processorShader.Dispatch(kernel, threadGroupX, threadGroupY, 1);

                return targetTexture;
            }
            catch
            {
                targetTexture.DisposeRenderTexture();
                throw;
            }
            finally
            {
                if (v3GradientTexture != null) Object.DestroyImmediate(v3GradientTexture);
            }
        }
    }
}
