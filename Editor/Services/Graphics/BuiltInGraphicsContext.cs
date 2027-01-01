#nullable enable
using System.Collections.Generic;
using net.puk06.TexStackEditor.Editor.Extension;
using net.puk06.TexStackEditor.Models;
using net.puk06.TexStackEditor.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    internal sealed class BuiltInGraphicsContext : ITSEGraphicsContext
    {
        private readonly HashSet<BuiltInSurface> _surfaces = new();
        private bool _disposed;

        public ITSEGraphicsSurface? CreateRenderTexture(int width, int height)
        {
            if (_disposed) return null;

            var renderTexture = RenderTextureExtensions.CreateRenderTexture(width, height);
            if (renderTexture == null) return null;

            return Track(new BuiltInSurface(renderTexture));
        }

        public ITSEGraphicsSurface? UploadTexture(Texture source)
        {
            if (_disposed) return null;

            var surface = CreateRenderTexture(source.width, source.height);
            if (surface is not BuiltInSurface builtInSurface || builtInSurface.RenderTexture == null)
            {
                surface?.Dispose();
                return null;
            }

            try
            {
                source.CopyTo(builtInSurface.RenderTexture);
                return builtInSurface;
            }
            catch
            {
                builtInSurface.Dispose();
                throw;
            }
        }

        public ITSEGraphicsSurface? Blend(ITSEGraphicsSurface baseTexture, ITSEGraphicsSurface layerTexture, LayerNodeConfiguration configuration)
        {
            if (_disposed) return null;
            if (baseTexture is not BuiltInSurface baseSurface || baseSurface.RenderTexture == null) return null;
            if (layerTexture is not BuiltInSurface layerSurface || layerSurface.RenderTexture == null) return null;

            var baseRenderTexture = baseSurface.RenderTexture;
            var layerRenderTexture = layerSurface.RenderTexture;

            var blenderShader = TSEShaderEngine.TextureBlenderComputeShader;
            if (blenderShader == null) TSEShaderEngine.LoadShaders();

            if (blenderShader == null)
            {
                LogUtils.LogError("Failed to load blender compute shader.");
                return null;
            }

            int kernel = blenderShader.FindKernel("CSMain");

            int canvasWidth = Mathf.Max(baseRenderTexture.width, layerRenderTexture.width);
            int canvasHeight = Mathf.Max(baseRenderTexture.height, layerRenderTexture.height);

            var baseScale = new Vector2((float)baseRenderTexture.width / canvasWidth, (float)baseRenderTexture.height / canvasHeight);
            var layerScale = new Vector2((float)layerRenderTexture.width / canvasWidth, (float)layerRenderTexture.height / canvasHeight);

            var targetSurface = (BuiltInSurface?)CreateRenderTexture(canvasWidth, canvasHeight);
            if (targetSurface?.RenderTexture == null)
            {
                targetSurface?.Dispose();
                return null;
            }

            try
            {
                blenderShader.SetTexture(kernel, "_BaseTex", baseRenderTexture);
                blenderShader.SetTexture(kernel, "_LayerTex", layerRenderTexture);
                blenderShader.SetTexture(kernel, "_TargetTex", targetSurface.RenderTexture);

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

                return targetSurface;
            }
            catch
            {
                targetSurface.Dispose();
                throw;
            }
        }

        public ITSEGraphicsSurface? Process(TSELayerNode node, ITSEGraphicsSurface sourceTexture)
        {
            if (_disposed) return null;
            if (sourceTexture is not BuiltInSurface sourceSurface || sourceSurface.RenderTexture == null) return null;

            var sourceRenderTexture = sourceSurface.RenderTexture;

            var processorShader = TSEShaderEngine.TextureProcessorComputeShader;
            if (processorShader == null) TSEShaderEngine.LoadShaders();

            if (processorShader == null)
            {
                LogUtils.LogError("Failed to load processor compute shader.");
                return null;
            }

            var targetSurface = (BuiltInSurface?)CreateRenderTexture(sourceSurface.Width, sourceSurface.Height);
            if (targetSurface?.RenderTexture == null)
            {
                targetSurface?.Dispose();
                return null;
            }

            static int convertColorValueToInt32(float colorValue) => Mathf.RoundToInt(colorValue * 255f);
            static int[] toInt32Array(Color color) => new int[4] { convertColorValueToInt32(color.r), convertColorValueToInt32(color.g), convertColorValueToInt32(color.b), convertColorValueToInt32(color.a) };

            Texture2D? v3GradientTexture = null;

            try
            {
                int kernel = processorShader.FindKernel("CSMain");

                processorShader.SetTexture(kernel, "_SourceTex", sourceRenderTexture);
                processorShader.SetTexture(kernel, "_TargetTex", targetSurface.RenderTexture);

                processorShader.SetBool("_UseMask", node.MaskConfiguration.IsEnabled && node.MaskConfiguration.MaskTexture != null);

                processorShader.SetTexture(kernel, "_MaskTex", (node.MaskConfiguration.IsEnabled && node.MaskConfiguration.MaskTexture != null) ? node.MaskConfiguration.MaskTexture : DummyRenderTexture.Instance);

                var maskScale = node.MaskConfiguration.MaskTexture == null ? new() : new Vector2((float)node.MaskConfiguration.MaskTexture.width / sourceSurface.Width, (float)node.MaskConfiguration.MaskTexture.height / sourceSurface.Height);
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

                int threadGroupX = Mathf.CeilToInt(sourceSurface.Width / 16.0f);
                int threadGroupY = Mathf.CeilToInt(sourceSurface.Height / 16.0f);
                processorShader.Dispatch(kernel, threadGroupX, threadGroupY, 1);

                return targetSurface;
            }
            catch
            {
                targetSurface.Dispose();
                throw;
            }
            finally
            {
                if (v3GradientTexture != null) Object.DestroyImmediate(v3GradientTexture);
            }
        }

        public RenderTexture? Materialize(ITSEGraphicsSurface surface)
        {
            if (_disposed) return null;
            if (surface is not BuiltInSurface builtInSurface) return null;

            return builtInSurface.Detach();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (var surface in new List<BuiltInSurface>(_surfaces))
            {
                surface.Dispose();
            }

            _surfaces.Clear();
        }

        private BuiltInSurface Track(BuiltInSurface surface)
        {
            _surfaces.Add(surface);
            return surface;
        }

        private sealed class BuiltInSurface : ITSEGraphicsSurface
        {
            internal RenderTexture? RenderTexture { get; private set; }

            internal BuiltInSurface(RenderTexture renderTexture)
            {
                RenderTexture = renderTexture;
            }

            public int Width => RenderTexture?.width ?? 0;
            public int Height => RenderTexture?.height ?? 0;

            internal RenderTexture? Detach()
            {
                var renderTexture = RenderTexture;
                RenderTexture = null;
                return renderTexture;
            }

            public void Dispose()
            {
                var renderTexture = RenderTexture;
                RenderTexture = null;
                renderTexture?.DisposeRenderTexture();
            }
        }
    }
}
