#nullable enable
using System;
using System.Collections.Generic;
using net.puk06.TexStackEditor.Editor.Config;
using net.puk06.TexStackEditor.Utils;

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    internal static class TSEGraphicsBackendSelector
    {
        private static readonly HashSet<string> _warnedKeys = new();

        internal static bool IsSupportedAtCompileTime(TSEGraphicsBackendKind kind)
        {
            return kind switch
            {
                TSEGraphicsBackendKind.BuiltIn => true,
#if TSE_CONTAINS_TEX_TRANS_TOOL
                TSEGraphicsBackendKind.TexTransCoreUnity => true,
#if CONTAINS_TTCE_WGPU
                TSEGraphicsBackendKind.TexTransCoreWgpu => true,
#endif
#endif
                _ => false,
            };
        }

        internal static bool IsWgpuBuildAvailable
        {
            get
            {
#if TSE_CONTAINS_TEX_TRANS_TOOL && CONTAINS_TTCE_WGPU
                return true;
#else
                return false;
#endif
            }
        }

        internal static List<TSEGraphicsBackendKind> GetAvailableBackends()
        {
            var result = new List<TSEGraphicsBackendKind>
            {
                TSEGraphicsBackendKind.BuiltIn,
            };

#if TSE_CONTAINS_TEX_TRANS_TOOL
            result.Add(TSEGraphicsBackendKind.TexTransCoreUnity);
#if CONTAINS_TTCE_WGPU
            result.Add(TSEGraphicsBackendKind.TexTransCoreWgpu);
#endif
#endif

            return result;
        }

        internal static string GetRequiredPackageName(TSEGraphicsBackendKind kind)
        {
            return kind switch
            {
                TSEGraphicsBackendKind.TexTransCoreUnity => "net.rs64.tex-trans-tool",
                TSEGraphicsBackendKind.TexTransCoreWgpu => "net.rs64.tex-trans-tool + net.rs64.ttce-wgpu",
                _ => string.Empty,
            };
        }

        internal static T ExecuteWithFallback<T>(Func<ITSEGraphicsContext, T> action)
        {
            var configured = TSEProjectConfig.instance.GraphicsBackend;

            if (!IsSupportedAtCompileTime(configured))
            {
                WarnOnce(
                    $"unsupported-{configured}",
                    $"Graphics backend '{configured}' is not available in this project. Required package: '{GetRequiredPackageName(configured)}'. Falling back to the built-in backend."
                );

                using var builtInContext = new BuiltInGraphicsContext();
                return action(builtInContext);
            }

            if (configured == TSEGraphicsBackendKind.BuiltIn)
            {
                using var builtInContext = new BuiltInGraphicsContext();
                return action(builtInContext);
            }

            try
            {
                using var context = CreateContext(configured);
                return action(context);
            }
            catch (TSEGraphicsBackendUnavailableException ex)
            {
                WarnOnce(
                    $"unavailable-{configured}",
                    $"Graphics backend '{configured}' is unavailable; falling back to the built-in backend.\n{ex.Message}"
                );

                using var builtInContext = new BuiltInGraphicsContext();
                return action(builtInContext);
            }
        }

        private static ITSEGraphicsContext CreateContext(TSEGraphicsBackendKind kind)
        {
            switch (kind)
            {
                case TSEGraphicsBackendKind.BuiltIn:
                    return new BuiltInGraphicsContext();

                case TSEGraphicsBackendKind.TexTransCoreUnity:
#if TSE_CONTAINS_TEX_TRANS_TOOL
                    return new TTCEGraphicsContext(useWgpu: false);
#else
                    throw new TSEGraphicsBackendUnavailableException("TexTransTool and TexTransCore Engine are not installed in this project.");
#endif

                case TSEGraphicsBackendKind.TexTransCoreWgpu:
#if TSE_CONTAINS_TEX_TRANS_TOOL && CONTAINS_TTCE_WGPU
                    return new TTCEGraphicsContext(useWgpu: true);
#else
                    throw new TSEGraphicsBackendUnavailableException("TTCE-Wgpu is not installed in this project.");
#endif

                default:
                    throw new TSEGraphicsBackendUnavailableException($"Unknown graphics backend: {kind}");
            }
        }

        private static void WarnOnce(string key, string message)
        {
            if (!_warnedKeys.Add(key)) return;
            LogUtils.LogWarning(message);
        }
    }
}
