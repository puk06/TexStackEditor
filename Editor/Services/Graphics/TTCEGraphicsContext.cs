#nullable enable
#if TSE_CONTAINS_TEX_TRANS_TOOL
using System;
using System.Collections.Generic;
using System.Reflection;
using net.puk06.TexStackEditor.Editor.Extension;
using net.puk06.TexStackEditor.Models;
using net.puk06.TexStackEditor.Utils;
using net.rs64.TexTransCore;
using net.rs64.TexTransTool;
using net.rs64.TexTransTool.MultiLayerImage;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Color = UnityEngine.Color;
#if CONTAINS_TTCE_WGPU
using net.rs64.TexTransCoreEngineForWgpu;
#endif

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    /// <summary>
    /// TexTransCore Engine と TexTransTool のシェーダー基盤を利用するグラフィックスバックエンド。
    /// Unity 実装 (TTCE-Unity) と wgpu 実装 (TTCE-Wgpu) の両方を扱います。
    /// </summary>
    internal sealed class TTCEGraphicsContext : ITSEGraphicsContext
    {
        private const string BlenderComputeName = "TSE_TextureBlender";
        private const string ProcessorComputeName = "TSE_TextureProcessor";

        private const int BlenderConstantFloatCount = 16;
        private const int ProcessorConstantFloatCount = 40;

        private readonly ITexTransToolForUnity _engine;
        private readonly bool _isWgpu;
        private readonly bool _disposeEngine;
        private readonly ITTComputeKey _blenderKey;
        private readonly ITTComputeKey _processorKey;

        private readonly HashSet<TTCESurface> _surfaces = new();
        private ITTRenderTexture? _dummyMask;
        private bool _disposed;

        internal TTCEGraphicsContext(bool useWgpu)
        {
            _isWgpu = useWgpu;

            try
            {
                if (useWgpu)
                {
                    _engine = CreateWgpuEngine();
                    _disposeEngine = true;
                }
                else
                {
                    _engine = CreateUnityEngine();
                    _disposeEngine = false;
                }

                var generalCompute = _engine.GetExKeyQuery<IQuayGeneraleComputeKey>();
                _blenderKey = ResolveGeneralComputeKey(generalCompute, BlenderComputeName);
                _processorKey = ResolveGeneralComputeKey(generalCompute, ProcessorComputeName);
            }
            catch
            {
                if (_disposeEngine && _engine is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                throw;
            }
        }

        public ITSEGraphicsSurface? CreateRenderTexture(int width, int height)
        {
            if (_disposed) return null;

            try
            {
                var renderTexture = _engine.CreateRenderTexture(width, height, TexTransCoreTextureChannel.RGBA);
                return Track(new TTCESurface(renderTexture, width, height));
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TSEGraphicsBackendUnavailableException("Failed to create a TexTransCore render texture.", ex);
            }
        }

        public ITSEGraphicsSurface? UploadTexture(Texture source)
        {
            if (_disposed) return null;

            RenderTexture? temporaryRenderTexture = null;
            try
            {
                temporaryRenderTexture = CreateTemporaryRenderTexture(source.width, source.height, GetTemporaryTextureFormat());
                UnityEngine.Graphics.Blit(source, temporaryRenderTexture);

                // Unity 実装では Graphics.CopyTexture、Wgpu 実装では ITexTransToolForUnity の
                // デフォルト実装が GPU リードバックとアップロードを行います。
                var renderTexture = _engine.UploadTexture(temporaryRenderTexture);
                return Track(new TTCESurface(renderTexture, source.width, source.height));
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TSEGraphicsBackendUnavailableException("Failed to upload a texture to TexTransCore Engine.", ex);
            }
            finally
            {
                if (temporaryRenderTexture != null)
                {
                    ReleaseTemporaryRenderTexture(temporaryRenderTexture);
                }
            }
        }

        public ITSEGraphicsSurface? Blend(ITSEGraphicsSurface baseTexture, ITSEGraphicsSurface layerTexture, LayerNodeConfiguration configuration)
        {
            if (_disposed) return null;
            if (baseTexture is not TTCESurface baseSurface || baseSurface.RenderTexture == null) return null;
            if (layerTexture is not TTCESurface layerSurface || layerSurface.RenderTexture == null) return null;

            int canvasWidth = Mathf.Max(baseSurface.Width, layerSurface.Width);
            int canvasHeight = Mathf.Max(baseSurface.Height, layerSurface.Height);

            var targetSurface = (TTCESurface?)CreateRenderTexture(canvasWidth, canvasHeight);
            if (targetSurface?.RenderTexture == null)
            {
                targetSurface?.Dispose();
                return null;
            }

            Span<float> constants = stackalloc float[BlenderConstantFloatCount];
            // CanvasInfo: canvas width, canvas height, base width, base height
            constants[0] = canvasWidth;
            constants[1] = canvasHeight;
            constants[2] = baseSurface.Width;
            constants[3] = baseSurface.Height;
            // LayerInfo: layer width, layer height, opacity, blend mode
            constants[4] = layerSurface.Width;
            constants[5] = layerSurface.Height;
            constants[6] = configuration.Opacity;
            constants[7] = (int)configuration.BlendMode;
            // CompositePosScale: normalized composite position, composite scale
            constants[8] = (float)configuration.CompositePosition.x / canvasWidth;
            constants[9] = (float)configuration.CompositePosition.y / canvasHeight;
            constants[10] = configuration.CompositeScale.x;
            constants[11] = configuration.CompositeScale.y;
            // CompositeRotation: rotation in degrees
            constants[12] = configuration.CompositeRotation;

            try
            {
                using var computeHandler = _engine.GetComputeHandler(_blenderKey);

                computeHandler.SetTexture(computeHandler.NameToID("BaseTex"), baseSurface.RenderTexture);
                computeHandler.SetTexture(computeHandler.NameToID("LayerTex"), layerSurface.RenderTexture);
                computeHandler.SetTexture(computeHandler.NameToID("TargetTex"), targetSurface.RenderTexture);
                computeHandler.UploadConstantsBuffer<float>(computeHandler.NameToID("gv"), constants);
                computeHandler.DispatchWithSize((canvasWidth, canvasHeight));

                return targetSurface;
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                targetSurface.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                targetSurface.Dispose();
                throw new TSEGraphicsBackendUnavailableException("Failed to execute the TexTransCore blender shader.", ex);
            }
        }

        public ITSEGraphicsSurface? Process(TSELayerNode node, ITSEGraphicsSurface sourceTexture)
        {
            if (_disposed) return null;
            if (sourceTexture is not TTCESurface sourceSurface || sourceSurface.RenderTexture == null) return null;

            var sourceRenderTexture = sourceSurface.RenderTexture;

            var targetSurface = (TTCESurface?)CreateRenderTexture(sourceSurface.Width, sourceSurface.Height);
            if (targetSurface?.RenderTexture == null)
            {
                targetSurface?.Dispose();
                return null;
            }

            Texture2D? v3GradientTexture = null;
            TTCESurface? maskSurface = null;
            TTCESurface? gradientSurface = null;

            try
            {
                static int convertColorValueToInt32(float colorValue) => Mathf.RoundToInt(colorValue * 255f);

                bool useMask = node.MaskConfiguration.IsEnabled && node.MaskConfiguration.MaskTexture != null;
                int maskWidth = 1;
                int maskHeight = 1;
                float maskScaleX = 0f;
                float maskScaleY = 0f;
                ITTRenderTexture maskRenderTexture;

                if (useMask)
                {
                    maskSurface = (TTCESurface?)UploadTexture(node.MaskConfiguration.MaskTexture!);
                    if (maskSurface?.RenderTexture == null)
                    {
                        targetSurface.Dispose();
                        return null;
                    }

                    maskRenderTexture = maskSurface.RenderTexture;
                    maskWidth = maskSurface.Width;
                    maskHeight = maskSurface.Height;
                    maskScaleX = (float)maskSurface.Width / sourceSurface.Width;
                    maskScaleY = (float)maskSurface.Height / sourceSurface.Height;
                }
                else
                {
                    maskRenderTexture = GetDummyMask();
                }

                var v3Settings = node.ColorAdjustmentConfiguration.V3ColorSettings;
                v3GradientTexture = v3Settings.Gradient.ToTexture(v3Settings.Resolution);
                gradientSurface = (TTCESurface?)UploadTexture(v3GradientTexture);
                if (gradientSurface?.RenderTexture == null)
                {
                    targetSurface.Dispose();
                    return null;
                }

                Span<float> constants = stackalloc float[ProcessorConstantFloatCount];
                // SizeInfo: source width, source height, mask width, mask height
                constants[0] = sourceSurface.Width;
                constants[1] = sourceSurface.Height;
                constants[2] = maskWidth;
                constants[3] = maskHeight;
                // MaskParams: useMask, mask selection type, isBackgroundTransparent, mask scale x
                constants[4] = useMask ? 1f : 0f;
                constants[5] = (int)node.MaskConfiguration.MaskSelectionType;
                constants[6] = node.MaskConfiguration.MaskBlendSettings.IsBackgroundTransparent ? 1f : 0f;
                constants[7] = maskScaleX;
                // MaskParams2: mask scale y, color adjustment enabled, color mode, advanced color enabled
                constants[8] = maskScaleY;
                constants[9] = node.ColorAdjustmentConfiguration.IsEnabled ? 1f : 0f;
                constants[10] = (int)node.ColorAdjustmentConfiguration.Mode;
                constants[11] = node.AdvancedColorConfiguration.IsEnabled ? 1f : 0f;

                FillColor(constants, 12, node.ColorAdjustmentConfiguration.NormalColorSettings.SourceColor, convertColorValueToInt32);
                FillColor(constants, 16, node.ColorAdjustmentConfiguration.NormalColorSettings.TargetColor, convertColorValueToInt32);

                // V1Params: weight, minimum
                constants[20] = node.ColorAdjustmentConfiguration.V1ColorSettings.Weight;
                constants[21] = node.ColorAdjustmentConfiguration.V1ColorSettings.Minimum;
                // V2Params: weight, radius, minimum, includeOutside
                constants[24] = node.ColorAdjustmentConfiguration.V2ColorSettings.Weight;
                constants[25] = node.ColorAdjustmentConfiguration.V2ColorSettings.Radius;
                constants[26] = node.ColorAdjustmentConfiguration.V2ColorSettings.Minimum;
                constants[27] = node.ColorAdjustmentConfiguration.V2ColorSettings.IncludeOutside ? 1f : 0f;
                // V3Params: gradient width
                constants[28] = v3Settings.Resolution;
                // Advanced0: hue, saturation, value, brightness
                constants[32] = node.AdvancedColorConfiguration.Hue / 360f;
                constants[33] = node.AdvancedColorConfiguration.Saturation;
                constants[34] = node.AdvancedColorConfiguration.Value;
                constants[35] = node.AdvancedColorConfiguration.Brightness;
                // Advanced1: contrast, gamma, exposure, transparency
                constants[36] = node.AdvancedColorConfiguration.Contrast;
                constants[37] = node.AdvancedColorConfiguration.Gamma;
                constants[38] = node.AdvancedColorConfiguration.Exposure;
                constants[39] = node.AdvancedColorConfiguration.Transparency;

                using var computeHandler = _engine.GetComputeHandler(_processorKey);

                computeHandler.SetTexture(computeHandler.NameToID("SourceTex"), sourceRenderTexture);
                computeHandler.SetTexture(computeHandler.NameToID("TargetTex"), targetSurface.RenderTexture);
                computeHandler.SetTexture(computeHandler.NameToID("MaskTex"), maskRenderTexture);
                computeHandler.SetTexture(computeHandler.NameToID("V3Gradient"), gradientSurface.RenderTexture);
                computeHandler.UploadConstantsBuffer<float>(computeHandler.NameToID("gv"), constants);
                computeHandler.DispatchWithSize((sourceSurface.Width, sourceSurface.Height));

                return targetSurface;
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                targetSurface.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                targetSurface.Dispose();
                throw new TSEGraphicsBackendUnavailableException("Failed to execute the TexTransCore processor shader.", ex);
            }
            finally
            {
                maskSurface?.Dispose();
                gradientSurface?.Dispose();
                if (v3GradientTexture != null) UnityEngine.Object.DestroyImmediate(v3GradientTexture);
            }
        }

        public RenderTexture? Materialize(ITSEGraphicsSurface surface)
        {
            if (_disposed) return null;
            if (surface is not TTCESurface ttceSurface || ttceSurface.RenderTexture == null) return null;

            int width = ttceSurface.Width;
            int height = ttceSurface.Height;

            if (_isWgpu && (width < 64 || height < 64))
            {
                throw new TSEGraphicsBackendUnavailableException("TTCE-Wgpu only supports readback of textures that are at least 64x64 pixels.");
            }

            var result = RenderTextureExtensions.CreateRenderTexture(width, height);
            if (result == null) return null;

            try
            {
                if (!_isWgpu)
                {
                    var referenceRenderTexture = _engine.GetReferenceRenderTexture(ttceSurface.RenderTexture);
                    CopyToRenderTexture(referenceRenderTexture, result);
                    return result;
                }

                var bytes = new byte[width * height * 4];
                _engine.DownloadTexture<byte>(bytes, TexTransCoreTextureFormat.Byte, ttceSurface.RenderTexture);

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                try
                {
                    texture.LoadRawTextureData(bytes);
                    texture.Apply(false, false);
                    CopyToRenderTexture(texture, result);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                }

                return result;
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                result.DisposeRenderTexture();
                throw;
            }
            catch (Exception ex)
            {
                result.DisposeRenderTexture();
                throw new TSEGraphicsBackendUnavailableException("Failed to read back the result from TexTransCore Engine.", ex);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (var surface in new List<TTCESurface>(_surfaces))
            {
                surface.Dispose();
            }
            _surfaces.Clear();

            _dummyMask?.Dispose();
            _dummyMask = null;

            if (_disposeEngine && _engine is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        private TTCESurface Track(TTCESurface surface)
        {
            _surfaces.Add(surface);
            return surface;
        }

        private ITTRenderTexture GetDummyMask()
        {
            _dummyMask ??= _engine.CreateRenderTexture(1, 1, TexTransCoreTextureChannel.RGBA);
            return _dummyMask;
        }

        private static void FillColor(Span<float> destination, int offset, Color color, Func<float, int> convert)
        {
            destination[offset + 0] = convert(color.r);
            destination[offset + 1] = convert(color.g);
            destination[offset + 2] = convert(color.b);
            destination[offset + 3] = convert(color.a);
        }

        private static ITTComputeKey ResolveGeneralComputeKey(IQuayGeneraleComputeKey generalCompute, string computeName)
        {
            try
            {
                return generalCompute.GenealCompute[computeName];
            }
            catch (Exception ex)
            {
                throw new TSEGraphicsBackendUnavailableException(
                    $"Compute shader '{computeName}' was not found. Make sure TexTransTool has imported the bundled .ttcomp shaders.",
                    ex
                );
            }
        }

        private GraphicsFormat GetTemporaryTextureFormat()
        {
            // Wgpu の UploadTexture はアップロード元のフォーマットを指定して変換できるため、常に Byte で渡します。
            if (_isWgpu) return GraphicsFormat.R8G8B8A8_UNorm;

            return _engine.PrimaryTextureFormat switch
            {
                TexTransCoreTextureFormat.UShort => GraphicsFormat.R16G16B16A16_UNorm,
                TexTransCoreTextureFormat.Half => GraphicsFormat.R16G16B16A16_SFloat,
                TexTransCoreTextureFormat.Float => GraphicsFormat.R32G32B32A32_SFloat,
                _ => GraphicsFormat.R8G8B8A8_UNorm,
            };
        }

        private static RenderTexture CreateTemporaryRenderTexture(int width, int height, GraphicsFormat format)
        {
            var renderTexture = new RenderTexture(width, height, 0, format)
            {
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            if (!renderTexture.Create())
            {
                UnityEngine.Object.DestroyImmediate(renderTexture);
                throw new TSEGraphicsBackendUnavailableException("Failed to create a temporary RenderTexture.");
            }

            return renderTexture;
        }

        private static void ReleaseTemporaryRenderTexture(RenderTexture renderTexture)
        {
            renderTexture.Release();
            UnityEngine.Object.DestroyImmediate(renderTexture);
        }

        private static void CopyToRenderTexture(Texture source, RenderTexture destination)
        {
            if (source == null)
            {
                throw new TSEGraphicsBackendUnavailableException("Source texture is null.");
            }

            if (source.width == destination.width && source.height == destination.height && source.graphicsFormat == destination.graphicsFormat)
            {
                UnityEngine.Graphics.CopyTexture(source, destination);
            }
            else
            {
                UnityEngine.Graphics.Blit(source, destination);
            }
        }

        private static ITexTransToolForUnity CreateUnityEngine()
        {
            const string typeName = "net.rs64.TexTransTool.TTCEUnityWithTTT4Unity, net.rs64.tex-trans-tool.runtime";
            var type = Type.GetType(typeName);
            if (type == null)
            {
                throw new TSEGraphicsBackendUnavailableException($"Type '{typeName}' was not found.");
            }

            try
            {
                var instance = Activator.CreateInstance(
                    type,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new object[] { new TSEUnityDiskUtil() },
                    null
                );

                if (instance is ITexTransToolForUnity engine) return engine;
                throw new TSEGraphicsBackendUnavailableException($"Type '{typeName}' does not implement ITexTransToolForUnity.");
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TSEGraphicsBackendUnavailableException("Failed to initialize the TexTransCore Engine Unity backend.", ex);
            }
        }

        private static ITexTransToolForUnity CreateWgpuEngine()
        {
#if CONTAINS_TTCE_WGPU
            try
            {
                var device = GetWgpuDevice();
                return device.GetTTCEWgpuContext();
            }
            catch (TSEGraphicsBackendUnavailableException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TSEGraphicsBackendUnavailableException("Failed to initialize the TexTransCore Engine wgpu backend.", ex);
            }
#else
            throw new TSEGraphicsBackendUnavailableException("TTCE-Wgpu is not installed in this project.");
#endif
        }

#if CONTAINS_TTCE_WGPU
        private static TTCEWgpuDeviceWithTTT4Unity? s_wgpuDevice;
        private static bool s_ownsWgpuDevice;
        private static bool s_wgpuReleaseHooksRegistered;

        private static TTCEWgpuDeviceWithTTT4Unity GetWgpuDevice()
        {
            if (s_wgpuDevice != null) return s_wgpuDevice;

            // TexTransTool が既にデバイスを保持している場合は、それを共有します。
            var holderType = Type.GetType("net.rs64.TexTransTool.TTCEWgpuDeviceWithTTT4UnityHolder, net.rs64.tex-trans-tool.editor");
            if (holderType != null)
            {
                try
                {
                    var deviceMethod = holderType.GetMethod("Device", BindingFlags.Public | BindingFlags.Static);
                    if (deviceMethod?.Invoke(null, null) is TTCEWgpuDeviceWithTTT4Unity sharedDevice)
                    {
                        s_wgpuDevice = sharedDevice;
                        s_ownsWgpuDevice = false;
                        return sharedDevice;
                    }
                }
                catch (Exception ex)
                {
                    LogUtils.LogWarning($"Failed to share the TexTransTool TTCE-Wgpu device; creating a dedicated device instead.\n{ex.Message}");
                }
            }

            s_wgpuDevice = new TTCEWgpuDeviceWithTTT4Unity();
            s_ownsWgpuDevice = true;

            if (!s_wgpuReleaseHooksRegistered)
            {
                s_wgpuReleaseHooksRegistered = true;
                AssemblyReloadEvents.beforeAssemblyReload += ReleaseOwnedWgpuDevice;
                EditorApplication.quitting += ReleaseOwnedWgpuDevice;
            }

            return s_wgpuDevice;
        }

        private static void ReleaseOwnedWgpuDevice()
        {
            if (s_wgpuDevice != null && s_ownsWgpuDevice)
            {
                s_wgpuDevice.Dispose();
            }
            s_wgpuDevice = null;
            s_ownsWgpuDevice = false;
        }
#endif

        private sealed class TSEUnityDiskUtil : ITexTransUnityDiskUtil
        {
            public ITTDiskTexture Wrapping(Texture2D texture2D)
            {
                throw new NotSupportedException("TexStackEditor uploads textures through RenderTextures.");
            }

            public ITTDiskTexture Wrapping(TTTImportedImage imported)
            {
                throw new NotSupportedException("TexStackEditor uploads textures through RenderTextures.");
            }

            public void LoadTexture(ITexTransToolForUnity ttce4u, ITTRenderTexture writeTarget, ITTDiskTexture diskTexture)
            {
                throw new NotSupportedException("TexStackEditor uploads textures through RenderTextures.");
            }
        }

        private sealed class TTCESurface : ITSEGraphicsSurface
        {
            private ITTRenderTexture? _renderTexture;

            internal TTCESurface(ITTRenderTexture renderTexture, int width, int height)
            {
                _renderTexture = renderTexture;
                Width = width;
                Height = height;
            }

            internal ITTRenderTexture? RenderTexture => _renderTexture;

            public int Width { get; }
            public int Height { get; }

            public void Dispose()
            {
                var renderTexture = _renderTexture;
                if (renderTexture == null) return;

                _renderTexture = null;
                renderTexture.Dispose();
            }
        }
    }
}
#endif
